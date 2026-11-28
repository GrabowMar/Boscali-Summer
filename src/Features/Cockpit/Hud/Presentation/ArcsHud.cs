using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Features.Hud.Domain;
using BoscaliSummer.Features.Hud.Domain.Scope;
using BoscaliSummer.Features.Hud.Presentation.Scope;
using BoscaliSummer.Features.Hud.Runtime;
using BoscaliSummer.Ui;
using BoscaliSummer.Ui.Fui;
using BoscaliSummer.Ui.Pure;

namespace BoscaliSummer.Features.Hud.Presentation
{
    internal sealed class ArcsHud
    {
        private const int Quads = 128;
        private const float PercentPt = HudType.Value, CaptionPt = HudType.Label, TickHalf = 6f, EndGap = 4f;

        private sealed class Side
        {
            public RectTransform Centre, Rot;
            public AvVector Mesh;
            public ScopeText Text;
            public int Signature = int.MinValue;
            public float X = float.NaN, Y, Axis = float.NaN;
        }

        private RectTransform canvasRoot, root;

        internal Transform Root => root;
        private readonly Side left = new Side(), right = new Side();
        private readonly NativeFlightArcs natives = new NativeFlightArcs();
        private readonly char[] scratch = new char[24];
        private float lastK;
        private bool drawing;

        public float Boot = 1f;

        private float level = float.NaN, need;
        private bool hasNeed, bingo;
        private bool bingoReached, jokerReached;

        internal bool Shown => drawing;
        internal bool NativesHidden => natives.Hidden;
        internal string NativeTexts => natives.TextAlphas();
        internal int FuelLit { get; private set; }
        internal int ThrottleLit { get; private set; }
        internal float FuelRadius { get; private set; }
        internal float FuelAxis { get; private set; }
        internal string ThrottleWord { get; private set; } = "";

        public void Read(Aircraft aircraft, BoardFrame frame)
        {
            if (aircraft == null || !frame.Fuel.Valid) { level = float.NaN; return; }
            level = frame.Fuel.Level;
            hasNeed = frame.Fuel.HasNeed;
            need = frame.Fuel.Need;
            bingo = frame.Fuel.Bingo;
        }

        private bool Ensure()
        {
            if (root != null && canvasRoot != null) return true;
            root = null;
            if (!NativeRefs.HudCanvas(out _, out Canvas canvas)) return false;
            canvasRoot = (RectTransform)canvas.transform;
            VanillaHudStyle.TryHudFont(out TMPro.TMP_FontAsset font, out Material fontMaterial);
            root = CombatAlerts.Holder(BoscaliSummer.Core.Ui.HudLayer.Ensure() ? BoscaliSummer.Core.Ui.HudLayer.Data : canvasRoot, "BoscaliArcs");
            group = root.gameObject.AddComponent<CanvasGroup>();
            group.interactable = group.blocksRaycasts = false;
            Build(left, "Fuel", font, fontMaterial);
            Build(right, "Throttle", font, fontMaterial);
            root.gameObject.SetActive(false);
            lastK = 0f;
            return true;
        }

        private void Build(Side s, string name, TMPro.TMP_FontAsset font, Material fontMaterial)
        {
            s.Centre = CombatAlerts.Holder(root, name);
            s.Rot = CombatAlerts.Holder(s.Centre, "Rot");
            s.Mesh = AvVector.Create(s.Rot, "Segments", Quads, BoscaliSummer.Core.Contracts.HudGlow.Stroke, BoscaliSummer.Core.Contracts.HudGlow.Alpha);
            s.Text = new ScopeText(CombatAlerts.Holder(s.Centre, "Words"), font, fontMaterial);
            s.Signature = int.MinValue;
            s.X = float.NaN;
            s.Axis = float.NaN;
        }

        public void Frame(bool want, Aircraft aircraft)
        {
            if (!want || aircraft == null || float.IsNaN(level) || !Ensure()) { Down(); return; }
            float k = canvasRoot.rect.height / 1080f;
            if (!(k > 0.01f)) { Down(); return; }
            if (!natives.Measure(canvasRoot, out NativeFlightArcs.Arc fuelArc, out NativeFlightArcs.Arc throttleArc, out float detent, out string word)) { Down(); return; }
            if (k != lastK) { root.localScale = new Vector3(k, k, 1f); lastK = k; }
            float canvasPerPixel = Screen.height > 0 ? canvasRoot.rect.height / Screen.height : 1f;
            float scale = canvasPerPixel > 0.01f ? k / canvasPerPixel : 1f;
            if (scale != devPerRef) { devPerRef = scale; left.Signature = right.Signature = int.MinValue; left.X = right.X = float.NaN; }

            ControlInputs inputs = aircraft.GetInputs();
            float throttle = Mathf.Clamp01(inputs != null ? inputs.throttle : 0f);
            VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;

            Color ink = Color.Lerp(palette.AllClear, VanillaHudStyle.InkHi, FlightArcs.InkLift), amber = palette.Warning;
            float bingoAt = hasNeed ? need : float.NaN, jokerAt = hasNeed ? Mathf.Min(need + FuelEndurance.JokerMargin, 1f) : float.NaN;
            bingoReached = bingo || (hasNeed && level <= bingoAt);
            jokerReached = hasNeed && level <= jokerAt;
            bool low = bingoReached || jokerReached || level <= FuelEndurance.WarningLevel;

            Place(left, fuelArc, k);
            Place(right, throttleArc, k);
            float fill = Mathf.Clamp01(Boot);
            FuelLit = FlightArcs.Lit(level * fill);
            ThrottleLit = FlightArcs.Lit(throttle * fill);
            int fuelFill = FlightArcs.Percent(level * fill), throttleFill = FlightArcs.Percent(throttle * fill);
            int fuelPct = FlightArcs.Percent(level);
            Color32 inkKey = ink, amberKey = amber;
            int colours = (inkKey.r << 16 | inkKey.g << 8 | inkKey.b) ^ (amberKey.r << 12 | amberKey.g << 4 | amberKey.b) * 31;
            float radius = fuelArc.Radius / k, thrRadius = throttleArc.Radius / k;

            int sigL = Mix(fuelFill, FlightArcs.Quant(bingoAt), FlightArcs.Quant(jokerAt), (low ? 1 : 0) | (bingoReached ? 2 : 0) | (jokerReached ? 4 : 0), fuelPct, (int)(radius * 2f), (int)(fuelArc.AxisDeg * 2f), colours);
            if (sigL != left.Signature)
            {
                PaintFuel(left, radius, fuelArc.AxisDeg, fuelFill * 0.01f, bingoAt, jokerAt, low, fuelPct, ink, amber);
                left.Signature = sigL;
            }
            int wordKey = word != null ? word.GetHashCode() : 0;
            int sigR = Mix(throttleFill, FlightArcs.Quant(detent), !float.IsNaN(detent) && throttleFill * 0.01f > detent ? 1 : 0, 0, wordKey, (int)(thrRadius * 2f), (int)(throttleArc.AxisDeg * 2f), colours);
            if (sigR != right.Signature)
            {
                PaintThrottle(right, thrRadius, throttleArc.AxisDeg, throttleFill * 0.01f, detent, word, ink, amber);
                right.Signature = sigR;
            }
            FuelRadius = fuelArc.Radius;
            FuelAxis = fuelArc.AxisDeg;
            ThrottleWord = word ?? "";

            if (!root.gameObject.activeSelf) root.gameObject.SetActive(true);
            drawing = true;
            natives.Hide();
        }

        private static int Mix(int a, int b, int c, int d, int e, int f, int g, int h)
        {
            unchecked
            {
                int x = a;
                x = x * 31 + b; x = x * 31 + c; x = x * 31 + d; x = x * 31 + e; x = x * 31 + f; x = x * 31 + g; x = x * 31 + h;
                return x;
            }
        }

        private static void Place(Side s, NativeFlightArcs.Arc arc, float k)
        {
            float x = Snap(arc.X / k), y = Snap(arc.Y / k);
            if (s.X != x || s.Y != y)
            {
                s.Centre.localPosition = new Vector3(x, y, 0f);
                s.X = x;
                s.Y = y;
            }
            if (Mathf.Abs(s.Axis - arc.AxisDeg) > 0.01f || float.IsNaN(s.Axis))
            {
                s.Rot.localRotation = Quaternion.Euler(0f, 0f, arc.AxisDeg);
                s.Axis = arc.AxisDeg;
            }
        }

        private void PaintFuel(Side s, float radius, float axis, float fill, float bingoAt, float jokerAt, bool low, int percent, Color ink, Color amber)
        {
            Rgba on = (low ? amber : ink).ToRgba(), hot = amber.ToRgba(), dim = ink.ToRgba().WithAlpha(HudInk.LineMid);
            AvQuadBuffer b = s.Mesh.Buffer;
            b.Clear();
            Stroke(b, radius, true, fill, on, float.NaN, on, ink.ToRgba().WithAlpha(FlightArcs.UnlitAlpha));
            if (!float.IsNaN(bingoAt)) Tick(b, radius, FlightArcs.At(bingoAt, true), bingoReached ? hot : dim);
            if (!float.IsNaN(jokerAt)) Tick(b, radius, FlightArcs.At(jokerAt, true), jokerReached ? hot : dim);
            s.Mesh.Commit();

            ScopeText t = s.Text;
            t.Begin();
            int n = low ? FlightArcs.PercentText(scratch, 0, percent) - 1 : 0;
            Ends(t, new System.ReadOnlySpan<char>(scratch, 0, n), true, "FUEL", axis, radius, true, amber, ink);
            t.End();
        }

        private void PaintThrottle(Side s, float radius, float axis, float fill, float detent, string word, Color ink, Color amber)
        {
            Rgba hi = Lift(ink).ToRgba(), dim = ink.ToRgba().WithAlpha(HudInk.LineMid);
            AvQuadBuffer b = s.Mesh.Buffer;
            b.Clear();
            Stroke(b, radius, false, fill, ink.ToRgba(), detent, hi, ink.ToRgba().WithAlpha(FlightArcs.UnlitAlpha));
            if (!float.IsNaN(detent)) Tick(b, radius, FlightArcs.At(detent, false), fill > detent ? hi : dim);
            s.Mesh.Commit();

            ScopeText t = s.Text;
            t.Begin();
            string w = word ?? "";
            bool pct = w.Length > 1 && w[w.Length - 1] == '%';
            Ends(t, System.MemoryExtensions.AsSpan(w, 0, pct ? w.Length - 1 : w.Length), pct, "THROTTLE", axis, radius, false, Lift(ink), ink);
            t.End();
        }

        private static void Stroke(AvQuadBuffer b, float radius, bool reversed, float fill, Rgba on, float detent, Rgba hot, Rgba track)
        {
            float split = float.IsNaN(detent) ? fill : Mathf.Min(fill, detent);
            Band(b, radius, FlightArcs.At(0f, reversed), FlightArcs.At(split, reversed), FlightArcs.LitWidth, on);
            if (fill > split) Band(b, radius, FlightArcs.At(split, reversed), FlightArcs.At(fill, reversed), FlightArcs.LitWidth, hot);
            Band(b, radius, FlightArcs.At(fill, reversed), FlightArcs.At(1f, reversed), FlightArcs.UnlitWidth, track);
        }

        private static void Band(AvQuadBuffer b, float radius, float from, float to, float width, Rgba c)
        {
            float span = to - from;
            if (Mathf.Abs(span) < 0.01f) return;
            int steps = Mathf.CeilToInt(Mathf.Abs(span) / FlightArcs.StepDeg);
            float hw = width * 0.5f, inner = radius - hw, outer = radius + hw, f = FlightArcs.Feather;
            Rgba clear = c.WithAlpha(0f), halo = c.WithAlpha(c.A * b.GlowAlpha);
            float g = width * b.Glow;
            float ca = Mathf.Cos(from * Mathf.Deg2Rad), sa = Mathf.Sin(from * Mathf.Deg2Rad);
            for (int i = 1; i <= steps; i++)
            {
                float a = (from + span * i / steps) * Mathf.Deg2Rad, cb = Mathf.Cos(a), sb = Mathf.Sin(a);
                Ring(b, ca, sa, cb, sb, inner, outer, c, c);
                if (g <= 0f)
                {
                    Ring(b, ca, sa, cb, sb, outer, outer + f, c, clear);
                    Ring(b, ca, sa, cb, sb, inner, inner - f, c, clear);
                }
                else
                {
                    Ring(b, ca, sa, cb, sb, outer, outer + g, halo, clear);
                    Ring(b, ca, sa, cb, sb, inner, Mathf.Max(0f, inner - g), halo, clear);
                }
                ca = cb;
                sa = sb;
            }
        }

        private static void Ring(AvQuadBuffer b, float ca, float sa, float cb, float sb, float r0, float r1, Rgba c0, Rgba c1) =>
            b.Add(ca * r0, sa * r0, cb * r0, sb * r0, cb * r1, sb * r1, ca * r1, sa * r1, c0, c0, c1, c1);

        private static void Tick(AvQuadBuffer b, float radius, float a, Rgba c)
        {
            float cos = Mathf.Cos(a * Mathf.Deg2Rad), sin = Mathf.Sin(a * Mathf.Deg2Rad);
            AvStrokes.Line(b, (radius - TickHalf) * cos, (radius - TickHalf) * sin, (radius + TickHalf) * cos, (radius + TickHalf) * sin, HudStroke.Standard, c, FlightArcs.Feather);
        }

        private static void Anchor(float axis, float r, float a, out float x, out float y)
        {
            float rad = (axis + a) * Mathf.Deg2Rad;
            x = Snap(r * Mathf.Cos(rad));
            y = Snap(-r * Mathf.Sin(rad));
        }

        private static float devPerRef = 1f;

        private static Color Lift(Color ink) => VanillaHudStyle.InkHi;

        private static float Snap(float refPx) => Mathf.Round(refPx * devPerRef) / devPerRef;

        private static void Ends(ScopeText t, System.ReadOnlySpan<char> value, bool percent, string caption, float axis, float radius, bool reversed, Color valueColour, Color captionColour)
        {
            Anchor(axis, radius, FlightArcs.At(1f, reversed), out float x, out float y);
            float vy = y - Snap(EndGap + PercentPt * 0.5f);
            if (value.Length > 0)
            {
                if (percent)
                {
                    t.Draw(value, x + 6f, vy, PercentPt, ScopeAlign.Right, valueColour, true);
                    t.Draw("%", x + 10f, vy + 2f, CaptionPt, ScopeAlign.Left, captionColour, false);
                }
                else t.Draw(value, x, vy, PercentPt, ScopeAlign.Center, valueColour, true);
            }
            Anchor(axis, radius, FlightArcs.At(0f, reversed), out x, out y);
            t.Draw(caption, x, y + Snap(EndGap + CaptionPt * 0.5f), CaptionPt, ScopeAlign.Center, captionColour, false);
        }

        public void ApplyFx(float alpha, float x, float y)
        {
            if (root == null) return;
            if (group != null && group.alpha != alpha) group.alpha = alpha;
            if (shiftX != x || shiftY != y || shiftK != lastK)
            {
                shiftX = x; shiftY = y; shiftK = lastK;
                root.anchoredPosition = new Vector2(x, y) * (lastK > 0.01f ? lastK : 1f);
            }
        }

        private CanvasGroup group;
        private float shiftX, shiftY, shiftK;

        public void Down()
        {
            natives.Show();
            drawing = false;
            if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
        }

        public void Fail() => Down();

        public void Destroy()
        {
            natives.Dispose();
            if (root != null) UnityEngine.Object.Destroy(root.gameObject);
            root = null;
            canvasRoot = null;
            group = null;
            drawing = false;
        }
    }
}
