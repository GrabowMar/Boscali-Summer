using System;
using System.Collections.Generic;
using System.Globalization;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Airframes.Domain;

/// <summary>An aircraft as lines, traced from its model by nomodkit-modelling's tools/outline.py: "x y x y;x y x y", thousandths of the longer half side.</summary>
internal sealed class CockpitOutline
{
    internal readonly struct Segment
    {
        public readonly float X0, Y0, X1, Y1, From, To; // From..To: its share of the whole drawing, 0 to 1
        public Segment(float x0, float y0, float x1, float y1, float from, float to) { X0 = x0; Y0 = y0; X1 = x1; Y1 = y1; From = from; To = to; }
    }

    public readonly float Span, Length;
    public readonly Segment[] Top, Side, Front;

    public CockpitOutline(float span, float length, string top, string side, string front)
    {
        Span = span;
        Length = length;
        Top = Read(top);
        Side = Read(side);
        Front = Read(front);
    }

    /// <summary>Half the longer side in metres: what 1 stands for in the top view.</summary>
    public float HalfSize => Math.Max(Span, Length) * 0.5f;

    private static Segment[] Read(string text)
    {
        var raw = new List<float[]>();
        float total = 0f;
        foreach (string line in (text ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string[] n = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i + 3 < n.Length; i += 2)
            {
                var s = new float[4];
                for (int k = 0; k < 4; k++) s[k] = int.Parse(n[i + k], CultureInfo.InvariantCulture) / 1000f;
                raw.Add(s);
                total += Size(s);
            }
        }
        var result = new Segment[raw.Count];
        float at = 0f;
        for (int i = 0; i < result.Length; i++)
        {
            float[] s = raw[i];
            float to = at + Size(s) / total;
            result[i] = new Segment(s[0], s[1], s[2], s[3], at, to);
            at = to;
        }
        return result;
    }

    private static float Size(float[] s) => (float)Math.Sqrt((s[2] - s[0]) * (s[2] - s[0]) + (s[3] - s[1]) * (s[3] - s[1])) + 1e-6f;

    /// <summary>Draws the part of a view that is done, 0 to 1, about a centre. r is half the longer side in units.</summary>
    internal static void Draw(GlassPainter g, Segment[] view, float cx, float cy, float r, GlassInk ink, float width, float done = 1f, float alpha = 1f)
    {
        for (int i = 0; i < view.Length; i++)
        {
            Segment s = view[i];
            if (s.From >= done) return;
            float t = done >= 1f || s.To <= done ? 1f : (done - s.From) / (s.To - s.From);
            float x1 = cx + r * (s.X0 + (s.X1 - s.X0) * t), y1 = cy - r * (s.Y0 + (s.Y1 - s.Y0) * t);
            g.Line(cx + r * s.X0, cy - r * s.Y0, x1, y1, ink, width, alpha);
            if (t < 1f) g.Dot(x1, y1, width * 1.8f, GlassInk.Data, alpha);
        }
    }
}

/// <summary>One screen of a cockpit: the mesh of the model and what it shows.</summary>
internal sealed class CockpitGlassScreen
{
    /// <summary>Name of the mesh; "A|B" takes B where a model has no A.</summary>
    public readonly string Node;
    /// <summary>Codes of its pages, the first one after the boot. Empty for the screen that carries the game's own map.</summary>
    public readonly string[] Pages;
    /// <summary>Size and distance from the eye in the model, for the pictures and the tests. In the game both are measured.</summary>
    public readonly float WidthCm, HeightCm, DistanceCm;

    /// <summary>Share of the glass that stays dark at the top, where the game's own captions lie over it.</summary>
    public float Clear;

    /// <summary>Read from a chair of its own, DistanceCm away: the desk of a crew that sits with its back to the pilot, the second pilot's half.</summary>
    public bool Chair;

    public bool Tactical => Pages.Length == 0;

    public CockpitGlassScreen(string node, float widthCm, float heightCm, float distanceCm, params string[] pages)
    {
        Node = node;
        WidthCm = widthCm;
        HeightCm = heightCm;
        DistanceCm = distanceCm;
        Pages = pages;
    }
}

/// <summary>All an aircraft hands over for its displays. One of these per aircraft, in its own file Domain/&lt;Id&gt;Glass.cs.</summary>
internal sealed class CockpitGlassSpec
{
    public readonly string Key, Designation, Name;
    public readonly Rgba Accent;
    public readonly CockpitOutline Outline;
    /// <summary>Six to eight real systems of this aircraft, in the order they wake up: "NAME|what is checked".</summary>
    public readonly string[] SelfTest;
    public readonly CockpitGlassScreen[] Screens;
    /// <summary>Makes this aircraft's special pages. A new set for each cockpit, since a page carries its live values.</summary>
    public readonly Func<GlassPage[]> Special;

    /// <summary>
    /// An instrument with a battery of its own instead of the aircraft's displays: it runs whatever the ignition says, and knows no engines and no gear,
    /// so it gives no alert about them.
    /// </summary>
    public bool Battery;

    /// <summary>
    /// For an aircraft that always appears in the air: its pilot sees the boot all the same, once, when taking the seat. Four seconds, the flight display first
    /// and readable after one and a half.
    /// </summary>
    public bool BootInAir;

    /// <summary>It has no legs and never lands: no gear on its pages, no alert about it.</summary>
    public bool NoGear;

    public CockpitGlassSpec(string key, string designation, string name, int accent, CockpitOutline outline, string[] selfTest,
        CockpitGlassScreen[] screens, Func<GlassPage[]> special = null)
    {
        Key = key;
        Designation = designation;
        Name = name;
        Accent = GlassRules.Rgb(accent);
        Outline = outline;
        SelfTest = selfTest;
        Screens = screens;
        Special = special;
    }

    /// <summary>The standard pages and this aircraft's own.</summary>
    public GlassPage[] MakePages()
    {
        var list = new List<GlassPage> { new GlassFlightPage(), new GlassEnginePage(), new GlassStoresPage(), new GlassSystemsPage() };
        if (Special != null) list.AddRange(Special());
        return list.ToArray();
    }
}

internal enum GlassGear : byte { Down, Up, Moving, None }

internal struct GlassEngine { public float Rpm, Thrust; public bool Failed; }

internal struct GlassStore { public string Name; public int Count, Full; public bool Selected; }

internal struct GlassPart
{
    /// <summary>Where it sits in the top view, as in <see cref="CockpitOutline"/>.</summary>
    public float X, Y;
    public float Health;
    public bool Lost;
    public string Name;
}

/// <summary>One line of the systems page.</summary>
internal struct GlassRow
{
    public string Label, Text, Unit;
    public float Value, Bar;
    public int Decimals;
    public GlassLevel Level;
}

/// <summary>A missile on its way here: degrees to the right of the nose, metres.</summary>
internal struct GlassThreat
{
    public float Bearing, Range;
    /// <summary>Seconds until it is here at its present closing speed; none while it does not close in.</summary>
    public float Seconds;
}

/// <summary>One weapon in the top view, as <see cref="GlassPart"/>, and the store it belongs to.</summary>
internal struct GlassStorePlace { public float X, Y; public int Store; }

internal struct GlassAlert { public string Text; public GlassLevel Level; }

/// <summary>What a cockpit knows about its aircraft. The kit fills the common part, the aircraft its own rows, alerts and pages.</summary>
internal sealed class GlassData
{
    public const int MaxEngines = 8, MaxStores = 14, MaxParts = 48, MaxRows = 9, MaxAlerts = 8, MaxThreats = 4, MaxMarks = 40;

    public CockpitGlassSpec Spec;
    public GlassPage[] Pages;
    public byte Faction; // 0 BDF, 1 PALA, 2 any other
    public bool Imperial;

    // Attitude moves with every frame, everything else at GlassRules.SlowHz.
    public float Pitch, Roll, Heading, PathUp, PathRight; // degrees; path: where the aircraft goes, seen from its nose
    public bool PathValid;

    public float Speed, Mach, Altitude, Height, Climb, Alpha = float.NaN, Load = 1f, LoadLimit = 9f, Throttle; // SI units; Alpha in degrees
    public float Fuel = 1f, Endurance = float.NaN, MissionTime = float.NaN;
    public GlassGear Gear;

    public readonly GlassEngine[] Engines = new GlassEngine[MaxEngines];
    public int EngineCount;
    public readonly GlassStore[] Stores = new GlassStore[MaxStores];
    public int StoreCount;
    public readonly GlassStorePlace[] Marks = new GlassStorePlace[MaxMarks];
    public int MarkCount;
    public string Countermeasure;
    public int CountermeasureCount = -1;
    public readonly GlassPart[] Parts = new GlassPart[MaxParts];
    public int PartCount;
    public readonly GlassRow[] Rows = new GlassRow[MaxRows];
    public int RowCount;
    public readonly GlassAlert[] Alerts = new GlassAlert[MaxAlerts];
    public int AlertCount;
    /// <summary>The nearest first.</summary>
    public readonly GlassThreat[] Threats = new GlassThreat[MaxThreats];
    public int ThreatCount;

    public float SpeedShown => Imperial ? Speed * 1.94384f : Speed * 3.6f;
    public float AltitudeShown => Imperial ? Altitude * 3.28084f : Altitude;
    public float HeightShown => Imperial ? Height * 3.28084f : Height;
    public float ClimbShown => Imperial ? Climb * 196.85f : Climb;
    public string SpeedUnit => Imperial ? "KT" : "KM/H";
    public string LengthUnit => Imperial ? "FT" : "M";
    public string ClimbUnit => Imperial ? "FPM" : "M/S";

    public float RangeShown(float metres) => Imperial ? metres / 1852f : metres / 1000f;
    public string RangeUnit => Imperial ? "NM" : "KM";

    public T Page<T>() where T : GlassPage
    {
        for (int i = 0; i < Pages.Length; i++) if (Pages[i] is T page) return page;
        return null;
    }

    public GlassPage Find(string code)
    {
        for (int i = 0; i < Pages.Length; i++) if (Pages[i].Code == code) return Pages[i];
        return null;
    }

    public void BeginSample() => RowCount = AlertCount = ThreatCount = 0;

    public void Threat(float bearing, float range, float seconds = float.NaN)
    {
        int at = ThreatCount < MaxThreats ? ThreatCount++ : MaxThreats - 1;
        if (at == MaxThreats - 1 && ThreatCount == MaxThreats && Threats[at].Range > 0f && Threats[at].Range < range) return;
        while (at > 0 && Threats[at - 1].Range > range) { Threats[at] = Threats[at - 1]; at--; }
        Threats[at] = new GlassThreat { Bearing = bearing, Range = range, Seconds = seconds };
    }

    /// <summary>A system and its state in a word: "WING", "FOLDED".</summary>
    public void Row(string label, string text, GlassLevel level = GlassLevel.None)
    {
        if (RowCount < MaxRows) Rows[RowCount++] = new GlassRow { Label = label, Text = text, Level = level, Bar = -1f };
    }

    /// <summary>A system and its value. bar from 0 to 1 draws a bar under it, negative draws none.</summary>
    public void Row(string label, float value, string unit, int decimals = 0, GlassLevel level = GlassLevel.None, float bar = -1f)
    {
        if (RowCount < MaxRows) Rows[RowCount++] = new GlassRow { Label = label, Value = value, Unit = unit, Decimals = decimals, Level = level, Bar = bar };
    }

    /// <summary>The alert line shows warnings before cautions, the first one named first.</summary>
    public void Alert(GlassLevel level, string text)
    {
        if (level < GlassLevel.Caution || AlertCount >= MaxAlerts) return;
        int at = AlertCount++;
        while (at > 0 && Alerts[at - 1].Level < level) { Alerts[at] = Alerts[at - 1]; at--; }
        Alerts[at] = new GlassAlert { Text = text, Level = level };
    }

    public GlassLevel Worst => AlertCount > 0 ? Alerts[0].Level : GlassLevel.Normal;
}

/// <summary>A page inside the standard frame.</summary>
internal abstract class GlassPage
{
    /// <summary>Three or four letters for the tab.</summary>
    public abstract string Code { get; }
    public abstract string Title { get; }

    /// <summary>Draws the page into the area the frame leaves free, at GlassRules.SlowHz.</summary>
    public abstract void Draw(GlassPainter g, GlassData d, GlassRect area);

    /// <summary>What has to follow every frame. Lines and areas only, no text.</summary>
    public virtual void DrawLive(GlassPainter g, GlassData d, GlassRect area) { }

    /// <summary>Values for the pictures and the tests.</summary>
    public virtual void Sample() { }

    /// <summary>As CockpitGlassSample: 0 calm, 1 in trouble, 2 the longest values.</summary>
    public virtual void Sample(int state) => Sample();
}

/// <summary>What an aircraft's own script does to feed its displays. It sits on the aircraft itself; the kit finds and calls it.</summary>
internal interface ICockpitGlassFeed
{
    /// <summary>Called at GlassRules.SlowHz while the player looks at the displays. Add rows and alerts, fill your own pages.</summary>
    void Feed(GlassData data);
}

/// <summary>The frame round every page: header, alert line, tabs.</summary>
internal static class GlassFrame
{
    /// <summary>A low, wide strip has no height to give away: alerts and tabs move into the header.</summary>
    public static bool Strip(float w, float h) => h < 90f && w > 2.4f * h;

    /// <summary>A screen as low as a hand's breadth has no alert line and no tabs: the worst alert takes the place of the title.</summary>
    public static bool Low(float w, float h) => h < 75f && !Strip(w, h);

    public static GlassRect Area(float w, float h, int pages)
    {
        if (Strip(w, h) || Low(w, h))
        {
            const float head = GlassRules.Margin + GlassRules.Header + GlassRules.Gap;
            return new GlassRect(GlassRules.Margin, head, w - 2f * GlassRules.Margin, h - head - GlassRules.Margin);
        }
        float top = GlassRules.Margin + GlassRules.Header + GlassRules.Gap + GlassRules.Alert + GlassRules.Gap;
        float bottom = GlassRules.Margin + (pages > 1 ? GlassRules.Tabs + GlassRules.Gap : 0f);
        return new GlassRect(GlassRules.Margin, top, w - 2f * GlassRules.Margin, h - top - bottom);
    }

    public static void Draw(GlassPainter g, GlassData d, GlassPage page, string[] codes)
    {
        const float m = GlassRules.Margin;
        float w = g.W - 2f * m, mid = m + GlassRules.Header * 0.5f;
        float a = g.Alpha;
        g.Alpha = 1f;
        g.Fill(0f, 0f, g.W, g.H, GlassInk.Ground);
        g.Alpha = a;

        // Header: page, aircraft, mission time
        g.Fill(m, m, w, GlassRules.Header, GlassInk.Card);
        g.Fill(m, m, 2.2f, GlassRules.Header, GlassInk.Accent);
        g.Line(m, m + GlassRules.Header, m + w, m + GlassRules.Header, GlassInk.Accent, GlassRules.Thin, 0.7f);
        if (Strip(g.W, g.H)) { StripHeader(g, d, page, codes, new GlassRect(m, m, w, GlassRules.Header)); return; }
        if (Low(g.W, g.H))
        {
            bool alarm = d.AlertCount > 0;
            GlassInk tone = alarm ? GlassRules.Ink(d.Alerts[0].Level) : GlassInk.Data;
            if (alarm && d.Alerts[0].Level == GlassLevel.Warning) g.Fill(m, m, w, GlassRules.Header, tone);
            string head = alarm ? d.Alerts[0].Text : page.Title;
            float headRoom = w - (d.AlertCount > 1 ? 14.5f : 8f);
            g.Text(m + 5.5f, mid, head, g.Measure(head, GlassRules.Text) > headRoom ? GlassRules.Small : GlassRules.Text, alarm && d.Alerts[0].Level == GlassLevel.Warning ? GlassInk.Dark : tone, GlassAlign.Left, headRoom);
            if (d.AlertCount > 1) g.Number(m + w - 2f, mid, d.AlertCount - 1, 0, GlassRules.Small, d.Alerts[0].Level == GlassLevel.Warning ? GlassInk.Dark : GlassInk.Label, GlassAlign.Right, true);
            return;
        }
        float time = g.Measure("00:00:00", GlassRules.Text, GlassFace.Number);
        float name = g.Measure(d.Spec.Designation, GlassRules.Text);
        float title = g.Measure(page.Title, GlassRules.Value);
        float left = m + 5.5f, right = m + w - 2.5f;
        bool showName = title + name + time + 16f < right - left;
        bool showTime = title + time + 8f < right - left;
        g.Text(left, mid, page.Title, GlassRules.Value, GlassInk.Data, GlassAlign.Left, right - left - (showTime ? time + 6f : 0f));
        if (showTime) g.Clock(right, mid, d.MissionTime, GlassRules.Text, GlassInk.Label);
        if (showName) g.Text(right - time - 5f, mid, d.Spec.Designation, GlassRules.Text, GlassInk.Accent, GlassAlign.Right);

        Alerts(g, d, new GlassRect(m, m + GlassRules.Header + GlassRules.Gap, w, GlassRules.Alert));
        if (codes != null && codes.Length > 1) Tabs(g, page.Code, codes, new GlassRect(m, g.H - m - GlassRules.Tabs, w, GlassRules.Tabs));
    }

    private static void StripHeader(GlassPainter g, GlassData d, GlassPage page, string[] codes, GlassRect r)
    {
        float left = r.X + 5.5f, right = r.Right - 2.5f;
        g.Text(left, r.MidY, page.Title, GlassRules.Value, GlassInk.Data);
        left += g.Measure(page.Title, GlassRules.Value) + 6f;
        g.Clock(right, r.MidY, d.MissionTime, GlassRules.Text, GlassInk.Label);
        right -= g.Measure("00:00:00", GlassRules.Text, GlassFace.Number) + 5f;
        if (codes != null && codes.Length > 1)
        {
            float w = codes.Length * 19f;
            Tabs(g, page.Code, codes, new GlassRect(right - w, r.Y + 1.4f, w, r.H - 2.8f));
            right -= w + 5f;
        }
        Alerts(g, d, new GlassRect(left, r.Y + 1.4f, right - left, r.H - 2.8f));
    }

    private static void Alerts(GlassPainter g, GlassData d, GlassRect r)
    {
        if (d.AlertCount == 0)
        {
            g.Line(r.X, r.MidY, r.X + 6f, r.MidY, GlassInk.Line, GlassRules.Line);
            g.Text(r.X + 9f, r.MidY, "NO ALERTS", GlassRules.Small, GlassInk.Off);
            float end = r.X + 9f + g.Measure("NO ALERTS", GlassRules.Small) + 3f;
            g.Line(end, r.MidY, r.Right, r.MidY, GlassInk.Line, GlassRules.Line);
            return;
        }
        // A warning is a filled box, a caution an outlined one: they differ without colour too.
        float x = r.X;
        for (int i = 0; i < d.AlertCount; i++)
        {
            GlassAlert alert = d.Alerts[i];
            float w = g.Measure(alert.Text, GlassRules.Text) + 7f;
            int rest = d.AlertCount - i;
            bool small = r.W < 100f; // no room to count the others
            float room = r.Right - x - (rest > 1 && !small ? 12f : 0f);
            if (small && i > 0)
            {
                if (r.Right - x > 9f) g.Number(r.Right - 1f, r.MidY, rest, 0, GlassRules.Small, GlassInk.Label, GlassAlign.Right, true);
                return;
            }
            if (w > room && i > 0) { g.Number(r.Right - 1.5f, r.MidY, rest, 0, GlassRules.Text, GlassInk.Label, GlassAlign.Right, true); return; }
            w = Math.Min(w, room);
            GlassInk ink = GlassRules.Ink(alert.Level);
            if (alert.Level == GlassLevel.Warning) g.Fill(x, r.Y, w, r.H, ink);
            else { g.Fill(x, r.Y, w, r.H, ink, 0.12f); g.Box(x, r.Y, w, r.H, ink, GlassRules.Thin); }
            g.Text(x + w * 0.5f, r.MidY, alert.Text, GlassRules.Text, alert.Level == GlassLevel.Warning ? GlassInk.Dark : ink, GlassAlign.Centre, w - 3f);
            x += w + 2f;
        }
    }

    private static void Tabs(GlassPainter g, string current, string[] codes, GlassRect r)
    {
        for (int i = 0; i < codes.Length; i++)
        {
            GlassRect t = r.Column(i, codes.Length, 1.6f);
            bool on = codes[i] == current;
            // Quiet, so that nothing outshines an alert.
            g.Fill(t, GlassInk.Card);
            if (on) g.Fill(t, GlassInk.Accent, 0.16f);
            g.Fill(t.X, t.Bottom - (on ? 1.6f : 0.6f), t.W, on ? 1.6f : 0.6f, on ? GlassInk.Accent : GlassInk.Line);
            g.Text(t.MidX, t.MidY - 0.3f, codes[i], GlassRules.Text, on ? GlassInk.Data : GlassInk.Label, GlassAlign.Centre, t.W - 2f);
        }
    }
}

/// <summary>The parts pages are made of.</summary>
internal static class GlassParts
{
    /// <summary>A field with its name on it. Gives back the room under the name.</summary>
    public static GlassRect Card(GlassPainter g, GlassRect r, string title = null, GlassLevel level = GlassLevel.None)
    {
        g.Fill(r, GlassInk.Card);
        if (level >= GlassLevel.Caution) g.Fill(r.X, r.Y, 1.2f, r.H, GlassRules.Ink(level));
        if (title == null) return r.Inset(GlassRules.Pad);
        g.Text(r.X + GlassRules.Pad, r.Y + 5f, title, GlassRules.Small, GlassInk.Label, GlassAlign.Left, r.W - 2f * GlassRules.Pad);
        return new GlassRect(r.X + GlassRules.Pad, r.Y + 9.5f, r.W - 2f * GlassRules.Pad, r.H - 9.5f - GlassRules.Pad);
    }

    /// <summary>A named number in a field: the name on top, the number under it, its unit small behind it.</summary>
    public static void Value(GlassPainter g, GlassRect r, string label, double value, int decimals, string unit, GlassInk ink = GlassInk.Data,
        float cap = GlassRules.Large, bool sign = false, int pad = 0)
    {
        g.Fill(r, GlassInk.Card);
        float unitW = unit == null ? 0f : g.Measure(unit, GlassRules.Small);
        bool inLine = r.H < 17.5f;
        // On one line the unit gives way to the number.
        if (inLine && unit != null && r.W - 2f * GlassRules.Pad - g.Measure(label, GlassRules.Small) - unitW - 4f < g.Measure("+00000", GlassRules.Text, GlassFace.Number)) { unit = null; unitW = 0f; }
        cap = inLine ? Math.Min(GlassRules.Value, r.H - 4f) : Math.Min(cap, r.H - 11f);
        float y = inLine ? r.MidY : r.Y + 9f + (r.H - 11.5f) * 0.5f;
        g.Text(r.X + GlassRules.Pad, inLine ? r.MidY : r.Y + 5f, label, GlassRules.Small, GlassInk.Label);
        if (unit != null) g.Text(r.Right - GlassRules.Pad, inLine ? r.MidY : r.Y + 5f, unit, GlassRules.Small, GlassInk.Label, GlassAlign.Right);
        float right = inLine ? r.Right - GlassRules.Pad - (unit == null ? 0f : unitW + 2f) : r.Right - GlassRules.Pad;
        float room = inLine ? right - r.X - GlassRules.Pad - g.Measure(label, GlassRules.Small) - 2f : r.W - 2f * GlassRules.Pad;
        g.Number(right, y, value, decimals, cap, ink, GlassAlign.Right, sign, pad, null, room);
    }

    /// <summary>A name and a number on one line without a field of its own; share from 0 to 1 draws a bar under it.</summary>
    public static void Line(GlassPainter g, GlassRect r, string label, double value, int decimals, GlassInk ink, float share = -1f, bool sign = false, int pad = 0)
    {
        float y = share >= 0f ? r.MidY - 1f : r.MidY;
        g.Text(r.X, y, label, GlassRules.Small, GlassInk.Label);
        g.Number(r.Right, y, value, decimals, GlassRules.Value, ink, GlassAlign.Right, sign, pad, null, r.W - g.Measure(label, GlassRules.Small) - 3f);
        if (share >= 0f) Bar(g, new GlassRect(r.X, r.Bottom - 2.2f, r.W, 1.6f), share, ink);
    }

    /// <summary>A named state in a word.</summary>
    public static void State(GlassPainter g, GlassRect r, string label, string text, GlassInk ink)
    {
        g.Fill(r, GlassInk.Card);
        bool inLine = r.H < 18f;
        if (inLine)
        {
            float used = g.Measure(label, GlassRules.Small) + 2f * GlassRules.Pad + 2f;
            g.Text(r.X + GlassRules.Pad, r.MidY, label, GlassRules.Small, GlassInk.Label);
            g.Text(r.Right - GlassRules.Pad, r.MidY, text, GlassRules.Text, ink, GlassAlign.Right, r.W - used);
            return;
        }
        g.Text(r.X + GlassRules.Pad, r.Y + 5f, label, GlassRules.Small, GlassInk.Label);
        g.Text(r.Right - GlassRules.Pad, r.Y + 9.5f + (r.H - 11.5f) * 0.5f, text, GlassRules.Value, ink, GlassAlign.Right, r.W - 2f * GlassRules.Pad);
    }

    /// <summary>A bar from 0 to 1. mark is a commanded or limiting value.</summary>
    public static void Bar(GlassPainter g, GlassRect r, float value, GlassInk ink, float mark = float.NaN)
    {
        value = Clamp01(value);
        g.Fill(r, GlassInk.Line, 0.55f);
        if (r.W >= r.H) g.Fill(r.X, r.Y, r.W * value, r.H, ink);
        else g.Fill(r.X, r.Bottom - r.H * value, r.W, r.H * value, ink);
        if (float.IsNaN(mark)) return;
        mark = Clamp01(mark);
        if (r.W >= r.H) g.Fill(r.X + r.W * mark - 0.6f, r.Y - 1.2f, 1.2f, r.H + 2.4f, GlassInk.Info);
        else g.Fill(r.X - 1.2f, r.Bottom - r.H * mark - 0.6f, r.W + 2.4f, 1.2f, GlassInk.Info);
    }

    /// <summary>A dial open at the bottom, with its value in the middle.</summary>
    public static void Dial(GlassPainter g, float cx, float cy, float radius, float value, float shown, int decimals, GlassInk ink, float cautionFrom = 2f, float warningFrom = 2f)
    {
        const float from = -130f, sweep = 260f;
        value = Clamp01(value);
        float band = Math.Max(1.6f, radius * 0.13f);
        g.Arc(cx, cy, radius, from, from + sweep, GlassInk.Line, band, 0.8f);
        if (cautionFrom < 1f) g.Arc(cx, cy, radius + band, from + sweep * cautionFrom, from + sweep * Math.Min(1f, warningFrom), GlassInk.Caution, 0.9f);
        if (warningFrom < 1f) g.Arc(cx, cy, radius + band, from + sweep * warningFrom, from + sweep, GlassInk.Warning, 0.9f);
        g.Arc(cx, cy, radius, from, from + sweep * value, ink, band);
        double rad = (from + sweep * value) * Math.PI / 180.0;
        float sx = (float)Math.Sin(rad), sy = -(float)Math.Cos(rad);
        g.Line(cx + sx * (radius - band * 1.4f), cy + sy * (radius - band * 1.4f), cx + sx * (radius + band * 0.9f), cy + sy * (radius + band * 0.9f), GlassInk.Data, GlassRules.Bold);
        g.Number(cx, cy, shown, decimals, Math.Min(GlassRules.Huge, Math.Max(GlassRules.Value, radius * 0.42f)), ink == GlassInk.Accent ? GlassInk.Data : ink, GlassAlign.Centre, false, 0, null, radius * 1.45f);
    }

    /// <summary>Inbound missiles as wedges round the aircraft, on the bearing they come from; the nearest full, the others outlined.</summary>
    public static void Threats(GlassPainter g, GlassData d, float cx, float cy, float r)
    {
        for (int i = d.ThreatCount - 1; i >= 0; i--)
        {
            double a = d.Threats[i].Bearing * Math.PI / 180.0;
            float x = (float)Math.Sin(a), y = -(float)Math.Cos(a), len = Math.Max(5f, r * 0.2f), half = len * 0.45f;
            float tx = cx + x * (r - len), ty = cy + y * (r - len), bx = cx + x * r, by = cy + y * r;
            if (i == 0) g.Triangle(tx, ty, bx - y * half, by + x * half, bx + y * half, by - x * half, GlassInk.Warning);
            else
            {
                g.Line(tx, ty, bx - y * half, by + x * half, GlassInk.Warning, GlassRules.Line);
                g.Line(tx, ty, bx + y * half, by - x * half, GlassInk.Warning, GlassRules.Line);
                g.Line(bx - y * half, by + x * half, bx + y * half, by - x * half, GlassInk.Warning, GlassRules.Line);
            }
        }
    }

    /// <summary>Rows of a list with a thin line between them.</summary>
    public static void Row(GlassPainter g, GlassRect r, in GlassRow row)
    {
        GlassInk ink = GlassRules.Ink(row.Level);
        float needs = g.Measure(row.Label, GlassRules.Small) + 4f + (row.Text != null ? g.Measure(row.Text, GlassRules.Small)
            : g.Measure("00000", GlassRules.Small, GlassFace.Number) + (row.Unit == null ? 0f : g.Measure(row.Unit, GlassRules.Small)));
        if (needs > r.W && r.H >= 12f)
        {
            // Name over value where a line is too short for both.
            float down = Math.Min(0.8f, (r.H - 12f) * 0.4f); // room to the line above
            g.Text(r.X, r.Y + 3.4f + down, row.Label, GlassRules.Small, GlassInk.Label, GlassAlign.Left, r.W);
            if (row.Text != null) g.Text(r.Right, r.Y + 9f + down, row.Text, GlassRules.Text, ink, GlassAlign.Right, r.W);
            else g.Number(r.Right, r.Y + 9f + down, row.Value, row.Decimals, GlassRules.Text, ink, GlassAlign.Right, false, 0, row.Unit == null ? null : row.Unit == "%" ? "%" : null, r.W);
            g.Line(r.X, r.Bottom - 0.4f, r.Right, r.Bottom - 0.4f, GlassInk.Line, GlassRules.Hair);
            return;
        }
        bool bar = row.Bar >= 0f && r.H >= 9.4f;
        float y = bar ? r.Y + (r.H - 3f) * 0.5f : r.MidY;
        float labelW = g.Measure(row.Label, GlassRules.Small) + 3f;
        g.Text(r.X, y, row.Label, GlassRules.Small, GlassInk.Label);
        if (row.Text != null) g.Text(r.Right, y, row.Text, GlassRules.Text, ink, GlassAlign.Right, r.W - labelW);
        else
        {
            float unitW = row.Unit == null ? 0f : g.Measure(row.Unit, GlassRules.Small) + 1.5f;
            if (row.Unit != null) g.Text(r.Right, y, row.Unit, GlassRules.Small, GlassInk.Label, GlassAlign.Right);
            g.Number(r.Right - unitW, y, row.Value, row.Decimals, GlassRules.Text, ink, GlassAlign.Right, false, 0, null, r.W - labelW - unitW);
        }
        if (bar) Bar(g, new GlassRect(r.X, r.Bottom - 2.6f, r.W, 1.6f), row.Bar, row.Level == GlassLevel.None ? GlassInk.Data : ink);
        else if (r.H >= 8.5f) g.Line(r.X, r.Bottom, r.Right, r.Bottom, GlassInk.Line, GlassRules.Hair);
    }

    public static float Clamp01(float v) => !(v > 0f) ? 0f : v < 1f ? v : 1f;

    public static GlassInk FuelInk(float fuel) => fuel < 0.07f ? GlassInk.Warning : fuel < 0.15f ? GlassInk.Caution : GlassInk.Data;
}

/// <summary>Names of the game in letters the displays have.</summary>
internal static class GlassNames
{
    private static readonly Dictionary<string, string> Known = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary><see cref="Clean"/>, worked out once for each text: for names and states that come back twelve times a second.</summary>
    public static string Kept(string text)
    {
        if (string.IsNullOrEmpty(text)) return "---";
        if (!Known.TryGetValue(text, out string result)) Known[text] = result = Clean(text);
        return result;
    }

    public static string Clean(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (char raw in text)
        {
            char c = char.ToUpperInvariant(raw);
            if (GlassFont.Has(c)) sb.Append(c);
            else if (c == '\u2013' || c == '\u2014' || c == '\u2011') sb.Append('-');
            else if (c == '\u00B7' || c == '_') sb.Append(' ');
        }
        return sb.ToString().Trim();
    }

    /// <summary>"BS_KR37_Wing_Outer_L" becomes "WING OUTER L".</summary>
    public static string Part(string node)
    {
        string text = node ?? "";
        int copy = text.IndexOf('(');
        if (copy > 0) text = text.Substring(0, copy);
        if (text.StartsWith("BS_", StringComparison.Ordinal)) text = text.Substring(3);
        string[] words = text.Split(new[] { '_', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        // The first word of our own parts is the aircraft's sign: letters and digits together.
        int first = words.Length > 1 && System.Linq.Enumerable.Any(words[0], char.IsDigit) ? 1 : 0;
        string name = Clean(string.Join(" ", words, first, words.Length - first));
        return name.Length == 0 ? "PART" : name.Length > 16 ? name.Substring(0, 16).TrimEnd() : name;
    }
}
