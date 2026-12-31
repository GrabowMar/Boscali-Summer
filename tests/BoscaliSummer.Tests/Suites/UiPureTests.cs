using System;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Tests.Suites;

internal static class UiPureTests
{
    private static readonly Rgba Accent = new(0.20f, 0.80f, 1.00f, 1f);
    private static readonly Rgba Friendly = new(0.25f, 0.70f, 1.00f, 1f);
    private static readonly Rgba Warning = new(0.95f, 0.72f, 0.25f, 1f);
    private static readonly Rgba Alert = new(1.00f, 0.30f, 0.25f, 1f);
    private static readonly Rgba Hostile = new(0.96f, 0.24f, 0.24f, 1f);
    private static readonly Rgba Neutral = new(0.70f, 0.74f, 0.78f, 1f);
    private static readonly Rgba Selected = new(1.00f, 0.85f, 0.35f, 1f);

    public static void Run()
    {
        TestRunner.BeginSuite("12. Core.Ui.Pure (Palette, StyleSheet, Layout, BindMath)");

        TestRunner.Run("key hints: Auto ends some seconds after liftoff, On and Off ignore the time", () =>
        {
            float limit = KeyHintRules.AutoSeconds;
            TestRunner.Assert(KeyHintRules.Alpha(KeyHintMode.Auto, 0f) == 1f);
            TestRunner.Assert(KeyHintRules.Alpha(KeyHintMode.Auto, limit - KeyHintRules.FadeSeconds / 2f) == 0.5f);
            TestRunner.Assert(KeyHintRules.Alpha(KeyHintMode.Auto, limit) == 0f);
            TestRunner.Assert(KeyHintRules.Alpha(KeyHintMode.On, limit * 2f) == 1f);
            TestRunner.Assert(KeyHintRules.Alpha(KeyHintMode.Off, 0f) == 0f);
            TestRunner.Assert(KeyHintRules.Toggle(KeyHintMode.Auto, 0f) == KeyHintMode.Off);
            TestRunner.Assert(KeyHintRules.Toggle(KeyHintMode.Auto, limit) == KeyHintMode.On);
        });

        TestRunner.Run("radio card: a bearing call leaves the words and becomes figures", () =>
        {
            string words = Core.Ai.Chatter.ChatterPlace.Take("Bandit, BRA 045, 22 kilometres, 3000 metres, hot. MiG.", out int bearing, out string place);
            TestRunner.Assert(words == "Bandit. MiG." && bearing == 45 && place == "045  22km  3000m  hot", words + "|" + place);
            Core.Ai.Chatter.ChatterPlace.Take("BRA 310, 12, 20 thousand", out bearing, out place);
            TestRunner.Assert(bearing == 310 && place == "310  12nm  20k ft", place);
            TestRunner.Assert(Core.Ai.Chatter.ChatterPlace.Take("Good hit.", out _, out place) == "Good hit." && place == null);
        });

        TestRunner.Run("key hints: rows without a key drop out, the rest keep their order, at most eight", () =>
        {
            var from = new System.Collections.Generic.List<KeyHint> { new("C", "menu"), new(null, "wing"), new("", "none") };
            for (int i = 0; i < 10; i++) from.Add(new KeyHint("F" + i, "row " + i));
            var rows = new System.Collections.Generic.List<KeyHint>();
            KeyHintRules.Select(from, rows);
            TestRunner.Assert(rows.Count == KeyHintRules.MaxRows);
            TestRunner.Assert(rows[0].Key == "C" && rows[1].Key == "F0" && rows[7].Key == "F6");
        });

        TestRunner.Run("AvStyleSheet parses :root vars, chaining, theme refs, state precedence & ignores legacy props", () =>
        {
            const string css = @"
/* Header comment */
:root {
  baseBg: #102030;
  ground: baseBg f0;
  ink: #E0F0FF;
  select: accent 80;
  friendly: friendly;
}
.row:ready {
  rail: 2 friendly;
  color: #FFFFFF;
}
.row {
  background: ground;
  border: 1 #405060;
  color: ink;
  rail: 2 #223344;
  height: 28;
  width: 200;
  grow: 1;
  opacity: 0.9;
  stroke: 1.5;
  dash: 4 2;
  glow: 0.5;
}
.row.active {
  background: #204060;
}
.a, .b {
  color: warning 80;
}
";
            AvStyleSheet sheet = AvStyleSheet.Parse(css);
            TestRunner.AssertEqual(0, sheet.Errors.Count, "valid stylesheet produces zero parse errors");
            TestRunner.AssertEqual(5, sheet.RuleCount, "5 expanded rules (.row:ready, .row, .row.active, .a, .b)");

            // :root variable chaining + hex alpha
            AvPaint ground = sheet.Paint("ground", default);
            TestRunner.AssertEqual(AvColorRef.Fixed, ground.Kind, "ground resolves to Fixed");
            TestRunner.AssertNear(0x10 / 255f, ground.Value.R, 1e-4f, "ground R");
            TestRunner.AssertNear(0x20 / 255f, ground.Value.G, 1e-4f, "ground G");
            TestRunner.AssertNear(0x30 / 255f, ground.Value.B, 1e-4f, "ground B");
            TestRunner.AssertNear(0xf0 / 255f, ground.Value.A, 1e-4f, "ground alpha from hex suffix");

            // Theme ref with alpha
            AvPaint sel = sheet.Paint("select", default);
            TestRunner.AssertEqual(AvColorRef.Accent, sel.Kind, "select resolves to Accent ref");
            TestRunner.AssertNear(0x80 / 255f, sel.Alpha, 1e-4f, "select alpha");

            // Missing paint falls back
            Rgba fb = new(0.11f, 0.22f, 0.33f, 0.44f);
            AvPaint missing = sheet.Paint("does-not-exist", fb);
            TestRunner.AssertEqual(AvColorRef.Fixed, missing.Kind, "missing paint uses fallback");
            TestRunner.AssertNear(0.11f, missing.Value.R, 1e-4f, "fallback R");

            // Base vs multi-class override regardless of class order
            AvStyle activeRow = sheet.Resolve("active row");
            TestRunner.AssertNear(0x20 / 255f, activeRow.Background.Value.R, 1e-4f, ".row.active overrides .row background");
            TestRunner.AssertNear(0x40 / 255f, activeRow.Border.Value.R, 1e-4f, ".row border retained after leading '1' skipped");
            TestRunner.AssertNear(0xE0 / 255f, activeRow.Color.Value.R, 1e-4f, ".row color preserved");

            // State rule overrides base rule even though :ready appeared BEFORE .row in sheet
            AvStyle readyRow = sheet.Resolve("row", "READY");
            TestRunner.AssertEqual(AvColorRef.Friendly, readyRow.Rail.Kind, ":ready rail overrides base .row rail");
            TestRunner.AssertNear(1f, readyRow.Color.Value.R, 1e-4f, ":ready color overrides base .row color");
            TestRunner.AssertNear(0x10 / 255f, readyRow.Background.Value.R, 1e-4f, "base background inherited in :ready");

            // Comma-separated selector
            AvStyle bStyle = sheet.Resolve("b");
            TestRunner.AssertEqual(AvColorRef.Warning, bStyle.Color.Kind, ".b gets Warning ref");
            TestRunner.AssertNear(0x80 / 255f, bStyle.Color.Alpha, 1e-4f, ".b alpha");

            // Cache hit returns identical style
            AvStyle readyCached = sheet.Resolve("row", "READY");
            TestRunner.AssertEqual(readyRow.Rail.Kind, readyCached.Rail.Kind, "cached state resolution matches");

            // Error diagnostics
            AvStyleSheet bad = AvStyleSheet.Parse("notaclass {}\n.bad { unknown-prop: #123456; color: nope; }\n.unclosed { color: #FFFFFF;");
            TestRunner.AssertEqual(4, bad.Errors.Count, "reports non-class selector, unknown property, bad color, and unclosed block");
        });

        TestRunner.Run("AvPalette resolves static roles, theme refs, states, Custom HSV & Compose overrides", () =>
        {
            // Null sheet -> AvTokens defaults + passed theme colors
            AvPalette def = AvPalette.FromSheet(null, Accent, Friendly, Warning, Alert, Hostile, Neutral, Selected);
            TestRunner.AssertNear(AvTokens.Ground.R, def.Ground.R, 1e-4f, "null sheet Ground falls back to AvTokens");
            TestRunner.AssertNear(Accent.R, def.Ready.R, 1e-4f, "null sheet Ready uses Accent");
            TestRunner.AssertNear(Warning.G, def.Caution.G, 1e-4f, "null sheet Caution uses Warning");
            TestRunner.AssertNear(Alert.R, def.Danger.R, 1e-4f, "null sheet Danger uses Alert");
            TestRunner.AssertNear(Friendly.B, def.RoleFriendly.B, 1e-4f, "null sheet RoleFriendly uses Friendly");
            TestRunner.AssertNear(Hostile.R, def.RoleHostile.R, 1e-4f, "null sheet RoleHostile uses Hostile");

            // Palette override precedence via AvThemes.Compose
            string baseCss = ":root { ground: #010203; surface: #111213; ink: #AAAAAA; select: accent 80; }";
            string paletteCss = ":root { ground: #304050; friendly: friendly 80; }";
            // Compose(palette, baseSheet) puts palette first and baseSheet second: later :root entry wins
            AvStyleSheet composed = AvStyleSheet.Parse(AvThemes.Compose(paletteCss, baseCss));
            AvPalette comp = AvPalette.FromSheet(composed, Accent, Friendly, Warning, Alert, Hostile, Neutral, Selected);
            TestRunner.AssertNear(0x01 / 255f, comp.Ground.R, 1e-4f, "later :root ground in baseSheet overrides earlier");
            TestRunner.AssertNear(0x80 / 255f, comp.Select.A, 1e-4f, "select accent alpha applied");
            TestRunner.AssertNear(0x80 / 255f, comp.RoleFriendly.A, 1e-4f, "friendly theme ref alpha applied");

            // Resolve & State & TryRole
            Rgba resolvedAcc = comp.Resolve(new AvPaint(AvColorRef.Selected, 0.5f), default);
            TestRunner.AssertNear(Selected.R, resolvedAcc.R, 1e-4f, "Resolve Selected R");
            TestRunner.AssertNear(0.5f, resolvedAcc.A, 1e-4f, "Resolve Selected alpha");
            TestRunner.AssertNear(1f, comp.State(AvState.Inert).A, 1e-4f, "State(Inert) forces alpha=1");
            TestRunner.AssertNear(comp.Ready.R, comp.State(AvState.Ready).R, 1e-4f, "State(Ready)");
            TestRunner.AssertNear(comp.Danger.R, comp.State(AvState.Danger).R, 1e-4f, "State(Danger)");
            TestRunner.Assert(comp.TryRole("surface-raised", out _) && comp.TryRole("hostile", out _) && !comp.TryRole("nope", out _),
                "TryRole resolves known roles and rejects unknown");

            // Custom HSV generation matches CustomPalette string round-trip within 1/255 quantization
            float keyHue = 195f, glassHue = 215f, glassTint = 0.75f;
            AvPalette custom = AvPalette.FromCustom(keyHue, glassHue, glassTint, Accent, Friendly, Warning, Alert, Hostile, Neutral, Selected);
            AvStyleSheet customSheet = AvStyleSheet.Parse(AvThemes.CustomPalette(keyHue, glassHue, glassTint));
            AvPalette parsedCustom = AvPalette.FromSheet(customSheet, Accent, Friendly, Warning, Alert, Hostile, Neutral, Selected);
            string[] roles =
            {
                "ground", "surface", "surface-raised", "surface-inert", "surface-sunken",
                "hairline", "frame", "ink", "ink-dim", "ink-muted",
                "key", "select", "ready", "caution", "effort", "danger", "info", "inert", "friendly", "hostile"
            };
            foreach (string role in roles)
            {
                bool hasDirect = custom.TryRole(role, out Rgba direct);
                bool hasParsed = parsedCustom.TryRole(role, out Rgba viaCss);
                TestRunner.Assert(hasDirect && hasParsed, $"role '{role}' resolved in both");
                TestRunner.AssertNear(viaCss.R, direct.R, 0.005f, $"Custom role '{role}' R");
                TestRunner.AssertNear(viaCss.G, direct.G, 0.005f, $"Custom role '{role}' G");
                TestRunner.AssertNear(viaCss.B, direct.B, 0.005f, $"Custom role '{role}' B");
                TestRunner.AssertNear(viaCss.A, direct.A, 0.005f, $"Custom role '{role}' A");
            }

            // TACTICAL is a fixed palette kept in code: it must parse clean and carry its own glass values
            AvStyleSheet tacticalSheet = AvStyleSheet.Parse(AvThemes.TacticalPalette);
            TestRunner.AssertEqual(0, tacticalSheet.Errors.Count, "TACTICAL palette parses with zero errors");
            AvPalette tactical = AvPalette.FromSheet(tacticalSheet, Accent, Friendly, Warning, Alert, Hostile, Neutral, Selected);
            foreach (string role in roles)
                TestRunner.Assert(tactical.TryRole(role, out _), $"TACTICAL resolves role '{role}'");
            TestRunner.AssertNear(0x10 / 255f, tactical.Ground.R, 1e-4f, "TACTICAL ground R");
            TestRunner.AssertNear(0xFA / 255f, tactical.Ground.A, 1e-4f, "TACTICAL ground alpha");
            TestRunner.AssertNear(0xD9 / 255f, tactical.Select.G, 1e-4f, "TACTICAL select G");

            // GlassTint clamping & contrast lift check
            AvPalette clampLow = AvPalette.FromCustom(40f, 200f, -2f, Accent, Friendly, Warning, Alert, Hostile, Neutral, Selected);
            AvPalette zeroTint = AvPalette.FromCustom(40f, 200f, 0f, Accent, Friendly, Warning, Alert, Hostile, Neutral, Selected);
            AvPalette clampHigh = AvPalette.FromCustom(40f, 200f, 5f, Accent, Friendly, Warning, Alert, Hostile, Neutral, Selected);
            AvPalette fullTint = AvPalette.FromCustom(40f, 200f, 1f, Accent, Friendly, Warning, Alert, Hostile, Neutral, Selected);
            TestRunner.AssertNear(zeroTint.Surface.R, clampLow.Surface.R, 1e-5f, "negative glassTint clamps to 0");
            TestRunner.AssertNear(fullTint.Surface.B, clampHigh.Surface.B, 1e-5f, "glassTint > 1 clamps to 1");
            TestRunner.Assert(Rgba.Contrast(custom.Ink, custom.SurfaceRaised.WithAlpha(1f)) >= 4.5f,
                "Custom ink meets >= 4.5 contrast over raised surface");
            TestRunner.Assert(Rgba.Contrast(custom.Ready, custom.SurfaceRaised.WithAlpha(1f)) >= 4.5f,
                "Custom ready meets >= 4.5 contrast over raised surface");
            TestRunner.Assert(Rgba.Contrast(custom.Frame.WithAlpha(1f), custom.SurfaceRaised.WithAlpha(1f)) >= 3.0f,
                "Custom frame meets >= 3.0 contrast over raised surface");
            TestRunner.Assert(Rgba.Contrast(tactical.Frame.WithAlpha(1f), tactical.SurfaceRaised.WithAlpha(1f)) >= 3.0f,
                "Tactical frame meets >= 3.0 contrast over raised surface");
            float readyDelta = Math.Abs(custom.Ready.R - custom.Key.R) + Math.Abs(custom.Ready.G - custom.Key.G) + Math.Abs(custom.Ready.B - custom.Key.B);
            TestRunner.Assert(readyDelta > 0.10f, "Custom ready is semantically distinct from select/key");
            AvPalette greenKey = AvPalette.FromCustom(152f, 200f, 0.6f, Accent, Friendly, Warning, Alert, Hostile, Neutral, Selected);
            float greenDelta = Math.Abs(greenKey.Ready.R - greenKey.Key.R) + Math.Abs(greenKey.Ready.G - greenKey.Key.G) + Math.Abs(greenKey.Ready.B - greenKey.Key.B);
            TestRunner.Assert(greenDelta > 0.08f, "Custom ready stays distinct even when keyHue matches mint");
        });

        TestRunner.Run("AvGridMath & AvFlowMath handle columns, spans, rows, zero/overflow widths", () =>
        {
            // Column count boundaries
            TestRunner.AssertEqual(1, AvGridMath.Columns(0f, 80f, 4f, 4), "zero width -> 1 col");
            TestRunner.AssertEqual(1, AvGridMath.Columns(80f, 80f, 4f, 4), "exact 1-col width -> 1 col");
            TestRunner.AssertEqual(1, AvGridMath.Columns(200f, 0f, 4f, 4), "zero minCellWidth -> 1 col");
            TestRunner.AssertEqual(1, AvGridMath.Columns(500f, 80f, 4f, 0), "maxColumns<=0 clamps to 1");
            TestRunner.AssertEqual(3, AvGridMath.Columns(310f, 100f, 5f, 4), "exact 3 cols (3*100 + 2*5 = 310)");
            TestRunner.AssertEqual(2, AvGridMath.Columns(309f, 100f, 5f, 4), "1px under 3 cols -> 2 cols");
            TestRunner.AssertEqual(4, AvGridMath.Columns(5000f, 100f, 5f, 4), "overflow width capped at maxColumns");

            // Cell width & X positions & multi-column spans
            float totalW = 310f, gap = 5f;
            float w1 = AvGridMath.CellWidth(totalW, 3, gap, span: 1);
            float w2 = AvGridMath.CellWidth(totalW, 3, gap, span: 2);
            float wFull = AvGridMath.CellWidth(totalW, 3, gap, span: 9);
            TestRunner.AssertNear(100f, w1, 1e-4f, "single-col width");
            TestRunner.AssertNear(205f, w2, 1e-4f, "2-col span includes internal gap");
            TestRunner.AssertNear(totalW, wFull, 1e-4f, "oversized span clamps to columns and fills totalWidth");
            TestRunner.AssertNear(w1, AvGridMath.CellWidth(totalW, 3, gap, span: 0), 1e-4f, "span<=0 clamps to 1");
            TestRunner.AssertNear(0f, AvGridMath.CellWidth(0f, 1, gap, span: 1), 1e-4f, "zero totalWidth single col -> 0");

            TestRunner.AssertNear(0f, AvGridMath.CellX(totalW, 3, -1, gap), 1e-4f, "negative colIndex clamps to 0");
            TestRunner.AssertNear(105f, AvGridMath.CellX(totalW, 3, 1, gap), 1e-4f, "colIndex=1 X");
            TestRunner.AssertNear(210f, AvGridMath.CellX(totalW, 3, 99, gap), 1e-4f, "overflow colIndex clamps to cols-1");

            // GridHeight & SlotAt
            TestRunner.AssertNear(0f, AvGridMath.GridHeight(0, 24f, 5f), 1e-4f, "0 rows -> 0 height");
            TestRunner.AssertNear(0f, AvGridMath.GridHeight(3, 0f, 5f), 1e-4f, "0 rowHeight -> 0 height");
            TestRunner.AssertNear(24f, AvGridMath.GridHeight(1, 24f, 5f), 1e-4f, "1 row has no trailing gap");
            TestRunner.AssertNear(82f, AvGridMath.GridHeight(3, 24f, 5f), 1e-4f, "3 rows = 3*24 + 2*5");

            AvSlot spanSlot = AvGridMath.SlotAt(totalW, 3, colIndex: 1, span: 2, y: 29f, rowHeight: 24f, gap: gap);
            TestRunner.AssertNear(105f, spanSlot.X, 1e-4f, "SlotAt X");
            TestRunner.AssertNear(29f, spanSlot.Y, 1e-4f, "SlotAt Y");
            TestRunner.AssertNear(205f, spanSlot.W, 1e-4f, "SlotAt spanned W");
            TestRunner.AssertNear(24f, spanSlot.H, 1e-4f, "SlotAt H");
            TestRunner.AssertNear(totalW, spanSlot.X + spanSlot.W, 1e-4f, "col 1 + span 2 reaches right edge");

            // AvFlowMath & PlaceMetric
            var flow = new AvFlowMath(200f, pad: 8f, gutter: 0f, gap: 5f);
            TestRunner.AssertNear(0f, flow.ContentHeight, 1e-4f, "empty flow ContentHeight == 0");
            AvSlot first = flow.Take(24f);
            TestRunner.AssertNear(8f, first.X, 1e-4f, "flow slot X == pad");
            TestRunner.AssertNear(184f, first.W, 1e-4f, "flow slot W == width - 2*pad");
            TestRunner.AssertNear(40f, flow.ContentHeight, 1e-4f, "1 slot height = pad + 24 + pad");
            flow.Reset();
            TestRunner.AssertNear(0f, flow.ContentHeight, 1e-4f, "Reset restores empty ContentHeight");
            TestRunner.Assert(AvFlowMath.PlaceMetric(120f, 50f, 20f, 40f).UnitOnTop, "PlaceMetric fits unit on top");
            TestRunner.Assert(AvFlowMath.PlaceMetric(70f, 50f, 20f, 40f).UnitByValue, "PlaceMetric falls back to unit by value");
            TestRunner.Assert(!AvFlowMath.PlaceMetric(40f, 50f, 20f, 40f).UnitShown, "PlaceMetric hides unit when too narrow");
        });

        TestRunner.Run("AvGridMath.FreeRow: a map label goes under the ones it would cover, and stays put otherwise", () =>
        {
            var placed = new[] { (X: 0f, Y: 100f, Width: 80f), (X: 10f, Y: 80f, Width: 80f), (X: 300f, Y: 100f, Width: 80f) };
            float Row(int count, float x, float y) => AvGridMath.FreeRow(placed, count, static l => l, x, y, 80f, 20f);
            TestRunner.AssertNear(100f, Row(0, 0f, 100f), 1e-3f, "the first label stays");
            TestRunner.AssertNear(80f, Row(1, 5f, 104f), 1e-3f, "the second goes under it");
            TestRunner.AssertNear(60f, Row(2, 5f, 104f), 1e-3f, "the third under both");
            TestRunner.AssertNear(100f, Row(3, 150f, 100f), 1e-3f, "one beside them stays");
            TestRunner.AssertNear(140f, Row(3, 0f, 140f), 1e-3f, "one above them stays");
            TestRunner.Assert(float.IsNaN(Row(3, 0f, float.NaN)) || float.IsFinite(Row(3, 0f, float.NaN)), "a bad position still ends");
        });

        TestRunner.Run("AvBindMath quantization, HashChars, DirtyKey & zero-alloc Span formatters", () =>
        {
            // QuantizeStep / QuantizeTenths / QuantizeInt
            TestRunner.AssertEqual(1, AvBindMath.QuantizeStep(0.25f, 0.5f), "QuantizeStep midpoint +");
            TestRunner.AssertEqual(-1, AvBindMath.QuantizeStep(-0.25f, 0.5f), "QuantizeStep midpoint -");
            TestRunner.AssertEqual(3, AvBindMath.QuantizeStep(3.4f, 0f), "QuantizeStep step<=0 rounds value");
            TestRunner.AssertEqual(AvBindMath.InvalidQuantized, AvBindMath.QuantizeStep(float.NaN, 1f), "NaN -> InvalidQuantized");
            TestRunner.AssertEqual(AvBindMath.InvalidQuantized, AvBindMath.QuantizeStep(float.PositiveInfinity, 1f), "+Inf -> InvalidQuantized");
            TestRunner.AssertEqual(int.MaxValue, AvBindMath.QuantizeStep(1e20f, 1f), "huge + clamps to int.MaxValue");
            TestRunner.AssertEqual(int.MinValue + 1, AvBindMath.QuantizeStep(-1e20f, 1f), "huge - clamps above InvalidQuantized");
            TestRunner.AssertEqual(12, AvBindMath.QuantizeTenths(1.24f), "QuantizeTenths 1.24");
            TestRunner.AssertEqual(13, AvBindMath.QuantizeTenths(1.26f), "QuantizeTenths 1.26");
            TestRunner.AssertEqual(43, AvBindMath.QuantizeInt(42.5f), "QuantizeInt 42.5");
            TestRunner.AssertEqual(-43, AvBindMath.QuantizeInt(-42.5f), "QuantizeInt -42.5");

            // HashChars
            ulong basis = AvBindMath.HashChars(null, 4);
            TestRunner.AssertEqual(14695981039346656037UL, basis, "null buf returns FNV offset basis");
            TestRunner.AssertEqual(basis, AvBindMath.HashChars(new[] { 'A', 'B' }, 0), "len<=0 returns FNV offset basis");
            char[] a = { 'H', 'D', 'G', 'X' };
            char[] b = { 'H', 'D', 'G', 'Y' };
            TestRunner.AssertEqual(AvBindMath.HashChars(a, 3), AvBindMath.HashChars(b, 3), "chars past len do not affect hash");
            TestRunner.Assert(AvBindMath.HashChars(a, 4) != AvBindMath.HashChars(b, 4), "chars within len change hash");
            TestRunner.Assert(AvBindMath.HashChars(a, 2) != AvBindMath.HashChars(a, 3), "different lengths change hash");

            // DirtyKey
            var dk = new DirtyKey();
            TestRunner.Assert(dk.Changed(0UL), "initial Changed(0) is true");
            TestRunner.Assert(!dk.Changed(0UL), "repeat Changed(0) is false");
            TestRunner.Assert(dk.Changed(1, 2), "Changed(1, 2) is true");
            TestRunner.Assert(!dk.Changed(1, 2), "repeat Changed(1, 2) is false");
            TestRunner.Assert(dk.Changed(1, 3), "Changed(1, 3) is true");
            dk.Reset();
            TestRunner.Assert(dk.Changed(1, 3), "Reset re-arms DirtyKey");

            // FormatInt
            Span<char> buf = stackalloc char[16];
            int n = AvBindMath.FormatInt(buf, -420);
            TestRunner.AssertEqual("-420", new string(buf.Slice(0, n)), "FormatInt negative");
            n = AvBindMath.FormatInt(buf, 0);
            TestRunner.AssertEqual("0", new string(buf.Slice(0, n)), "FormatInt zero");
            TestRunner.AssertEqual(0, AvBindMath.FormatInt(Span<char>.Empty, 5), "FormatInt empty span");
            n = AvBindMath.FormatInt(buf.Slice(0, 2), 12345);
            TestRunner.AssertEqual("--", new string(buf.Slice(0, n)), "FormatInt overflow writes '--'");

            // FormatFixed
            n = AvBindMath.FormatFixed(buf, 12.346f, 2);
            TestRunner.AssertEqual("12.35", new string(buf.Slice(0, n)), "FormatFixed 2 decimals");
            n = AvBindMath.FormatFixed(buf, 7.6f, -1);
            TestRunner.AssertEqual("8", new string(buf.Slice(0, n)), "FormatFixed negative decimals clamped to 0");
            n = AvBindMath.FormatFixed(buf, 1.5f, 9);
            TestRunner.AssertEqual("1.500", new string(buf.Slice(0, n)), "FormatFixed decimals > 3 clamped to 3");
            n = AvBindMath.FormatFixed(buf, float.NaN, 1);
            TestRunner.AssertEqual("--", new string(buf.Slice(0, n)), "FormatFixed NaN writes '--'");

            // FormatClock
            TestRunner.AssertEqual(0, AvBindMath.FormatClock(buf.Slice(0, 4), 10f), "FormatClock len<5 returns 0");
            n = AvBindMath.FormatClock(buf, -1f);
            TestRunner.AssertEqual("--:--", new string(buf.Slice(0, n)), "FormatClock negative writes '--:--'");
            n = AvBindMath.FormatClock(buf, float.NaN);
            TestRunner.AssertEqual("--:--", new string(buf.Slice(0, n)), "FormatClock NaN writes '--:--'");
            n = AvBindMath.FormatClock(buf, 0f);
            TestRunner.AssertEqual("0:00", new string(buf.Slice(0, n)), "FormatClock 0s");
            n = AvBindMath.FormatClock(buf, 65f);
            TestRunner.AssertEqual("1:05", new string(buf.Slice(0, n)), "FormatClock 65s");
            n = AvBindMath.FormatClock(buf, 3599f);
            TestRunner.AssertEqual("59:59", new string(buf.Slice(0, n)), "FormatClock 3599s");
            n = AvBindMath.FormatClock(buf, 3661.9f);
            TestRunner.AssertEqual("1:01:01", new string(buf.Slice(0, n)), "FormatClock 1h1m1s floors fractional sec");
        });

        TestRunner.EndSuite();
    }
}
