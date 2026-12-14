using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Presentation.Scope;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

internal sealed class ArcsHud
{
    // Two feathered arc passes, a moving pointer and the scale ticks.
    private const int Quads = 256;
    private const float CaptionPt = HudType.Body, TickHalf = 5f, EndGap = 6f;

    private sealed class Side
    {
        public RectTransform Centre, Rot;
        public AvVector Mesh;
        public ScopeText Text;
        public int Signature = int.MinValue;
        public float X = float.NaN, Y, Axis = float.NaN;
    }

    private RectTransform canvasRoot, measureRoot, root;

    internal Transform Root => root;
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
        if (!VanillaHudStyle.TryNativeAdditiveFont(out TMPro.TMP_FontAsset font, out Material fontMaterial))
            VanillaHudStyle.TryHudFont(out font, out fontMaterial);
        root = HudUi.CenterHolder(measureRoot, "BoscaliArcs");
        group = HudUi.QuietGroup(root.gameObject);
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
        // Use a fixed antialias fringe. A width-based glow also blooms the dark rail.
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
        ControlInputs inputs = aircraft.GetInputs();
        bool fuelReady = natives.MeasureFuel(measureRoot, out NativeFlightArcs.Arc fuelArc) && float.IsFinite(level);
        bool throttleReady = natives.MeasureThrottle(measureRoot, out NativeFlightArcs.Arc throttleArc, out float detent, out string word)
            && inputs != null && float.IsFinite(inputs.throttle);
        if (!fuelReady && !throttleReady) { Down(); return; }
        if (k != lastK) { root.localScale = new Vector3(k, k, 1f); lastK = k; }
        float canvasPerPixel = Screen.height > 0 ? canvasRoot.rect.height / Screen.height : 1f;
        float scale = canvasPerPixel > 0.01f ? k / canvasPerPixel : 1f;
        if (scale != devPerRef) { devPerRef = scale; left.Signature = right.Signature = int.MinValue; left.X = right.X = float.NaN; }

        float throttle = throttleReady ? Mathf.Clamp01(inputs.throttle) : 0f;
        VanillaHudStyle.Palette palette = VanillaHudStyle.Colours;

        Color ink = palette.AllClear, amber = palette.Warning;
        float bingoAt = hasNeed ? need : float.NaN, jokerAt = hasNeed ? Mathf.Min(need + FuelEndurance.JokerMargin, 1f) : float.NaN;
        bingoReached = bingo || (hasNeed && level <= bingoAt);
        jokerReached = hasNeed && level <= jokerAt;
        bool low = bingoReached || jokerReached || level <= FuelEndurance.CautionLevel;

        if (fuelReady) Place(left, fuelArc, k);
        if (throttleReady) Place(right, throttleArc, k);
        // The boot fade must never make either gauge indicate a false level.
        int throttleFill = FlightArcs.Percent(throttle);
        int fuelPct = FlightArcs.Percent(level);
        Color32 inkKey = ink, amberKey = amber;
        int colours = (inkKey.r << 16 | inkKey.g << 8 | inkKey.b) ^ (amberKey.r << 12 | amberKey.g << 4 | amberKey.b) * 31;
        float radius = fuelArc.Radius / k, thrRadius = throttleArc.Radius / k;

        int sigL = Mix(fuelPct, FlightArcs.Quant(bingoAt), FlightArcs.Quant(jokerAt), low ? 1 : 0, (bingoReached ? 2 : 0) | (jokerReached ? 4 : 0), (int)(radius * 2f), (int)(fuelArc.AxisDeg * 2f), colours);
        if (fuelReady && sigL != left.Signature)
        {
            PaintFuel(left, radius, fuelArc.AxisDeg, fuelPct * 0.01f, bingoAt, jokerAt, low, fuelPct, ink, amber);
            left.Signature = sigL;
        }
        int wordKey = word != null ? word.GetHashCode() : 0;
        int sigR = Mix(throttleFill, FlightArcs.Quant(detent), !float.IsNaN(detent) && throttleFill * 0.01f > detent ? 1 : 0, 0, wordKey, (int)(thrRadius * 2f), (int)(throttleArc.AxisDeg * 2f), colours);
        if (throttleReady && sigR != right.Signature)
        {
            PaintThrottle(right, thrRadius, throttleArc.AxisDeg, throttleFill, detent, word, ink);
            right.Signature = sigR;
        }

        fuelReady &= !left.Mesh.Buffer.Overflowed;
        throttleReady &= !right.Mesh.Buffer.Overflowed;
        AvLay.Show(left.Centre, fuelReady);
        AvLay.Show(right.Centre, throttleReady);
        AvLay.Show(root, fuelReady || throttleReady);
        bool visible = root.gameObject.activeInHierarchy;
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
        int n = FlightArcs.PercentText(scratch, 0, percent);
        Ends(t, new System.ReadOnlySpan<char>(scratch, 0, n), low ? "LOW FUEL" : "FUEL", axis, radius, true, low ? amber : ink);
        t.End();
    }

    private void PaintThrottle(Side s, float radius, float axis, int percent, float detent, string word, Color ink)
    {
        float fill = percent * 0.01f;
        Rgba hi = VanillaHudStyle.InkHi.ToRgba(), dim = ink.ToRgba().WithAlpha(HudInk.LineMid);
        AvQuadBuffer b = s.Mesh.Buffer;
        b.Clear();
        Stroke(b, radius, false, fill, ink.ToRgba(), detent, hi, ink.ToRgba().WithAlpha(FlightArcs.UnlitAlpha));
        if (!float.IsNaN(detent)) Tick(b, radius, FlightArcs.At(detent, false), fill > detent ? hi : dim);
        s.Mesh.Commit();

        ScopeText t = s.Text;
        t.Begin();
        Ends(t, FlightArcs.ThrottleText(word, percent, scratch), "THROTTLE", axis, radius, false, ink);
        t.End();
    }

    private static void Stroke(AvQuadBuffer b, float radius, bool reversed, float fill, Rgba on, float detent, Rgba hot, Rgba track)
    {
        float split = float.IsNaN(detent) ? fill : Mathf.Min(fill, detent);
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

    private static float Snap(float refPx) => Mathf.Round(refPx * devPerRef) / devPerRef;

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
