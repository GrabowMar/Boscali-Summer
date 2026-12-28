using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>
/// Draws the curved fuel and throttle gauges with joker, bingo and afterburner ticks in the cockpit HUD and hides the
/// game's own arcs while its replacements are visible.
/// </summary>
internal sealed class ArcsHud
{
    // Vanilla+: the joker and bingo ticks on the vanilla fuel arc. Default: its own fuel and throttle arcs
    // (two feathered passes, a pointer, the scale ticks and end captions) over the hidden vanilla gauges.
    private const int Quads = 256;
    private const float TickHalf = 5f, CaptionPt = NativeType.Label, EndGap = 6f;

    private sealed class Side
    {
        public RectTransform Centre, Rot;
        public AvVector Mesh;
        public ScopeText Text;
        public int Signature = int.MinValue;
        public float X = float.NaN, Y, Axis = float.NaN;
    }

    private RectTransform canvasRoot, measureRoot, root;
    private readonly Side left = new Side(), right = new Side();
    private readonly NativeFlightArcs natives = new NativeFlightArcs();
    private readonly char[] scratch = new char[24];
    private float lastK;

    public float Boot = 1f;

    private float level = float.NaN, need;
    private bool hasNeed, bingo;
    private bool bingoReached, jokerReached;

    public void Read(Aircraft aircraft, BoardFrame frame)
    {
        if (aircraft == null || !frame.Fuel.Valid || !float.IsFinite(frame.Fuel.Level)) { level = float.NaN; return; }
        level = frame.Fuel.Level;
        hasNeed = frame.Fuel.HasNeed;
        need = frame.Fuel.Need;
        bingo = frame.Fuel.Bingo;
    }

    private bool Ensure()
    {
        FlightHud flightHud = SceneSingleton<FlightHud>.i;
        Canvas canvas = flightHud != null ? flightHud.canvas : null;
        Transform hudCenter = flightHud != null ? flightHud.GetHUDCenter() : null;
        if (canvas == null || hudCenter == null) return false;
        if (root != null && canvasRoot == canvas.transform && measureRoot == hudCenter) return true;
        if (root != null) Destroy();
        canvasRoot = (RectTransform)canvas.transform;
        measureRoot = hudCenter as RectTransform;
        if (measureRoot == null) return false;
        root = HudUi.CenterHolder(measureRoot, "BoscaliArcs");
        group = HudUi.QuietGroup(root.gameObject);
        VanillaHudStyle.TryHudFont(out TMPro.TMP_FontAsset font, out Material fontMaterial);
        Build(left, "Fuel", font, fontMaterial);
        Build(right, "Throttle", font, fontMaterial);
        root.gameObject.SetActive(false);
        lastK = 0f;
        return true;
    }

    private void Build(Side s, string name, TMPro.TMP_FontAsset font, Material fontMaterial)
    {
        s.Centre = HudUi.CenterHolder(root, name);
        s.Rot = HudUi.CenterHolder(s.Centre, "Rot");
        // No glow: a width-based glow would also bloom the dark keyline.
        s.Mesh = AvVector.Create(s.Rot, "Segments", Quads);
        s.Text = new ScopeText(HudUi.CenterHolder(s.Centre, "Words"), font, fontMaterial);
        s.Signature = int.MinValue;
        s.X = float.NaN;
        s.Axis = float.NaN;
    }

    public void Frame(bool want, Aircraft aircraft)
    {
        if (!want || aircraft == null || !Ensure()) { Down(); return; }
        CameraStateManager cams = SceneSingleton<CameraStateManager>.i;
        Camera cam = cams != null ? cams.mainCamera : null;
        Vector3 bore = aircraft.cockpit != null ? aircraft.cockpit.transform.forward : aircraft.transform.forward;
        if (cam != null && Vector3.Dot(cam.transform.forward, bore) <= 0.15f) { Down(); return; }
        HeadMountedDisplay hmd = SceneSingleton<HeadMountedDisplay>.i;
        if (hmd != null && hmd.horizon != null && hmd.horizon.gameObject.activeInHierarchy) { Down(); return; }

        float k = canvasRoot.rect.height / 1080f;
        if (!(k > 0.01f)) { Down(); return; }
        bool visor = HudLooks.Default;
        ControlInputs inputs = visor ? aircraft.GetInputs() : null;
        NativeFlightArcs.Arc throttleArc = default;
        float detent = float.NaN;
        string word = null;
        bool fuelReady = natives.MeasureFuel(measureRoot, out NativeFlightArcs.Arc fuelArc) && float.IsFinite(level);
        bool throttleReady = visor && natives.MeasureThrottle(measureRoot, out throttleArc, out detent, out word) &&
            inputs is not null && float.IsFinite(inputs.throttle);
        if (!fuelReady && !throttleReady) { Down(); return; }
        if (k != lastK) { root.localScale = new Vector3(k, k, 1f); lastK = k; }
        float canvasPerPixel = Screen.height > 0 ? canvasRoot.rect.height / Screen.height : 1f;
        float scale = canvasPerPixel > 0.01f ? k / canvasPerPixel : 1f;
        if (scale != devPerRef) { devPerRef = scale; left.Signature = right.Signature = int.MinValue; left.X = right.X = float.NaN; }

        HudTokens tokens = VanillaHudStyle.Tokens;
        float bingoAt = hasNeed ? need : float.NaN, jokerAt = hasNeed ? Mathf.Min(need + FuelEndurance.JokerMargin, 1f) : float.NaN;
        bingoReached = bingo || (hasNeed && level <= bingoAt);
        jokerReached = hasNeed && level <= jokerAt;
        bool low = bingoReached || jokerReached || level <= FuelEndurance.CautionLevel;
        int fuelPct = FlightArcs.Percent(level);

        if (fuelReady) Place(left, fuelArc, k);
        if (throttleReady) Place(right, throttleArc, k);
        Color32 inkKey = tokens.Ink, amberKey = tokens.Caution;
        int colours = (inkKey.r << 16 | inkKey.g << 8 | inkKey.b) ^ (amberKey.r << 12 | amberKey.g << 4 | amberKey.b) * 31;
        float radius = fuelArc.Radius / k;

        int sigL = Mix(Key(bingoAt), Key(jokerAt), (bingoReached ? 2 : 0) | (jokerReached ? 4 : 0) | (low ? 8 : 0), (int)(radius * 2f), (int)(fuelArc.AxisDeg * 2f), colours,
            visor ? fuelPct : -1, HudLooks.Version);
        if (fuelReady && sigL != left.Signature)
        {
            PaintFuel(left, visor, radius, fuelArc.AxisDeg, fuelPct, bingoAt, jokerAt, low, tokens.InkRgba.WithAlpha(HudInk.LineMid), tokens.CautionRgba);
            left.Signature = sigL;
        }
        if (throttleReady)
        {
            int throttleFill = FlightArcs.Percent(Mathf.Clamp01(inputs.throttle));
            float thrRadius = throttleArc.Radius / k;
            int sigR = Mix(throttleFill, FlightArcs.Quant(detent), !float.IsNaN(detent) && throttleFill * 0.01f > detent ? 1 : 0, (int)(thrRadius * 2f), (int)(throttleArc.AxisDeg * 2f), colours,
                word?.GetHashCode() ?? 0, HudLooks.Version);
            if (sigR != right.Signature)
            {
                PaintThrottle(right, thrRadius, throttleArc.AxisDeg, throttleFill, detent, word);
                right.Signature = sigR;
            }
        }

        fuelReady &= !left.Mesh.Buffer.Overflowed;
        throttleReady &= !right.Mesh.Buffer.Overflowed;
        AvLay.Show(left.Centre, fuelReady);
        AvLay.Show(right.Centre, throttleReady);
        AvLay.Show(root, fuelReady || throttleReady);
        bool visible = visor && root.gameObject.activeInHierarchy &&
            (HudLayer.Over == null || HudLayer.Over.Group == null || HudLayer.Over.Group.alpha > 0.01f);
        natives.TakeOver(visible && fuelReady, visible && throttleReady);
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

    // Nothing else repaints the ticks, so key them finer than FlightArcs.Quant's 1/44 steps (about 4 px on the arc).
    private static int Key(float fraction) => float.IsNaN(fraction) ? -1 : Mathf.RoundToInt(Mathf.Clamp01(fraction) * 1000f);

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

    private void PaintFuel(Side s, bool own, float radius, float axis, int percent, float bingoAt, float jokerAt, bool low, Rgba dim, Rgba hot)
    {
        AvQuadBuffer b = s.Mesh.Buffer;
        b.Clear();
        ScopeText t = s.Text;
        t.Begin();
        if (own)
        {
            Color ink = VanillaHudStyle.Ink, tone = low ? VanillaHudStyle.Caution : ink;
            Stroke(b, radius, true, percent * 0.01f, tone.ToRgba(), float.NaN, tone.ToRgba(), ink.ToRgba().WithAlpha(FlightArcs.UnlitAlpha));
            int n = FlightArcs.PercentText(scratch, 0, percent);
            Ends(t, new System.ReadOnlySpan<char>(scratch, 0, n), low ? MfdStrings.Hud.LowFuel : MfdStrings.Hud.Fuel, axis, radius, true, tone);
        }
        if (!float.IsNaN(bingoAt)) Tick(b, radius, FuelAngle(bingoAt, own), bingoReached ? hot : dim);
        if (!float.IsNaN(jokerAt)) Tick(b, radius, FuelAngle(jokerAt, own), jokerReached ? hot : dim);
        s.Mesh.Commit();
        t.End();
    }

    // Default's own arc spans FlightArcs.At; the vanilla FuelGauge needle sweeps 14 - 28 * fuel degrees.
    private static float FuelAngle(float fraction, bool own) =>
        own ? FlightArcs.At(fraction, true) : Mathf.Lerp(FlightArcs.FuelNativeHalfDeg, -FlightArcs.FuelNativeHalfDeg, fraction);

    private void PaintThrottle(Side s, float radius, float axis, int percent, float detent, string word)
    {
        float fill = percent * 0.01f;
        Color ink = VanillaHudStyle.Ink;
        Rgba on = ink.ToRgba(), hi = VanillaHudStyle.InkHi.ToRgba(), dim = on.WithAlpha(HudInk.LineMid);
        AvQuadBuffer b = s.Mesh.Buffer;
        b.Clear();
        Stroke(b, radius, false, fill, on, detent, hi, on.WithAlpha(FlightArcs.UnlitAlpha));
        if (!float.IsNaN(detent)) Tick(b, radius, FlightArcs.At(detent, false), fill > detent ? hi : dim);
        s.Mesh.Commit();

        ScopeText t = s.Text;
        t.Begin();
        Ends(t, FlightArcs.ThrottleText(word, percent, scratch), MfdStrings.Hud.Throttle, axis, radius, false, ink);
        t.End();
    }

    private static void Stroke(AvQuadBuffer b, float radius, bool reversed, float fill, Rgba on, float detent, Rgba hot, Rgba track)
    {
        Rgba edge = HudInk.TextEdge.WithAlpha(0.58f);
        float split = float.IsNaN(detent) ? fill : Mathf.Min(fill, detent);
        Band(b, radius, -FlightArcs.HalfSpanDeg, FlightArcs.HalfSpanDeg, FlightArcs.LitWidth + 1.5f, edge);
        Band(b, radius, FlightArcs.At(0f, reversed), FlightArcs.At(split, reversed), FlightArcs.LitWidth, on);
        if (fill > split) Band(b, radius, FlightArcs.At(split, reversed), FlightArcs.At(fill, reversed), FlightArcs.LitWidth, hot);
        Band(b, radius, FlightArcs.At(fill, reversed), FlightArcs.At(1f, reversed), FlightArcs.UnlitWidth, track);
        // Quarter marks stay inside the arc. Only the reference ticks cross it.
        for (int i = 1; i <= 3; i++)
        {
            float a = FlightArcs.At(i * 0.25f, reversed) * Mathf.Deg2Rad;
            float x = Mathf.Cos(a), y = Mathf.Sin(a);
            float end = radius - (i == 2 ? 10f : 8f);
            AvStrokes.Line(b, (radius - 5f) * x, (radius - 5f) * y, end * x, end * y, HudStroke.Hairline, track);
        }
        if (fill > 0f && fill < 1f)
        {
            float angle = FlightArcs.At(fill, reversed) * Mathf.Deg2Rad;
            float x = Mathf.Cos(angle), y = Mathf.Sin(angle);
            AvStrokes.Line(b, (radius + 1f) * x, (radius + 1f) * y, (radius + 9f) * x, (radius + 9f) * y, 3f, edge);
            AvStrokes.Line(b, radius * x, radius * y, (radius + 8f) * x, (radius + 8f) * y, HudStroke.Standard, fill > split ? hot : on, FlightArcs.Feather);
        }
    }

    private static void Band(AvQuadBuffer b, float radius, float from, float to, float width, Rgba c)
    {
        float span = to - from;
        if (Mathf.Abs(span) < 0.01f) return;
        int steps = Mathf.CeilToInt(Mathf.Abs(span) / FlightArcs.StepDeg);
        AvStrokes.Arc(b, 0f, 0f, radius, from, to, steps, width, c, FlightArcs.Feather);
    }

    private static void Tick(AvQuadBuffer b, float radius, float angleDeg, Rgba c)
    {
        float a = angleDeg * Mathf.Deg2Rad, cos = Mathf.Cos(a), sin = Mathf.Sin(a);
        HudKey.Line(b, (radius - TickHalf) * cos, (radius - TickHalf) * sin, (radius + TickHalf) * cos, (radius + TickHalf) * sin, HudStroke.Heavy, c);
    }

    private static void Anchor(float axis, float r, float a, out float x, out float y)
    {
        float rad = (axis + a) * Mathf.Deg2Rad;
        x = Snap(r * Mathf.Cos(rad));
        y = Snap(-r * Mathf.Sin(rad));
    }

    private static float devPerRef = 1f;

    private static float Snap(float refPx) => Mathf.Round(refPx * devPerRef) / devPerRef;

    // ScopeText is y-down: the value sits past the arc's full end, the caption past its empty end.
    private static void Ends(ScopeText t, System.ReadOnlySpan<char> value, string caption, float axis, float radius, bool reversed, Color colour)
    {
        float offset = Snap(EndGap + CaptionPt * 0.5f);
        Anchor(axis, radius, FlightArcs.At(1f, reversed), out float x, out float y);
        t.Draw(value, x, y - offset, CaptionPt, ScopeAlign.Center, colour, true);
        Anchor(axis, radius, FlightArcs.At(0f, reversed), out x, out y);
        t.Draw(caption, x, y + offset, CaptionPt, ScopeAlign.Center, colour, true);
    }

    public void ApplyFx(float alpha, float x, float y)
    {
        if (root == null) return;
        alpha *= Mathf.Lerp(0.65f, 1f, Boot);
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
        natives.TakeOver(false, false);
        if (root != null && root.gameObject.activeSelf) root.gameObject.SetActive(false);
    }

    public void Fail() => Down();

    public void Destroy()
    {
        natives.Dispose();
        if (root != null) UnityEngine.Object.Destroy(root.gameObject);
        root = null;
        canvasRoot = null;
        measureRoot = null;
        group = null;
    }
}
