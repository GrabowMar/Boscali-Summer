using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class VanillaMfdRebuild
{
    private static AvControl[] MakeButtons(AvFlow flow, params AvControl.Spec[] items) => flow.Buttons(items).Controls;

    internal static class GlassKit
    {
        public static Color Picked() =>
            AvStyleHost.FuiColor("picked", AvTheme.Picked);

        public static Color Sunken() =>
            AvStyleHost.FuiColor("surface-sunken", AvInk.Ground);

        public static Color Card() =>
            AvStyleHost.FuiColor("surface", AvInk.Surface);

        public static Color Raised() =>
            AvStyleHost.FuiColor("surface-raised", AvInk.Raised);

        public static Color Slot() =>
            AvStyleHost.FuiColor("inert", AvInk.Raised);

        public static Color Hairline() =>
            AvStyleHost.FuiColor("hairline", AvInk.Hairline);

        public static Color Frame() =>
            AvStyleHost.FuiColor("frame", AvInk.Frame);

        public static Color FriendlyBlue() =>
            AvStyleHost.FuiColor("info", AvInk.Friendly);

        public static Color Select() =>
            AvStyleHost.FuiColor("select", AvInk.Select);

        public static Color StateColor(AvState state) =>
            state == AvState.Inert ? AvInk.Muted : AvInk.State(state);

        // The narrow edge is a second cue for selected layers when the theme is monochrome.
        // A checkbox already has a shape change, so it only needs the tonal change.
        public static void Toggle(AvFrame frame, TMP_Text title, TMP_Text glyph, bool on, bool hovered,
            bool enabled, TMP_Text status = null, bool rail = true)
        {
            Color select = Select();
            Color fill = hovered && enabled ? Raised() : Card();
            if (on) fill = Color.Lerp(fill, select, hovered && enabled ? .17f : .09f);
            if (!enabled) fill = fill.WithAlpha(.55f);
            frame.Paint(fill, Color.clear);
            frame.SetLeftBar(rail && on ? 3f : 0f, enabled ? select : select.WithAlpha(.55f));

            Color baseBack = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
            Rgba background = Color.Lerp(baseBack, fill, fill.a).ToRgba();
            Color labelInk = AvTheme.Unity(AvThemes.Lift((on || hovered ? AvInk.Ink : AvInk.Dim).ToRgba(), background));
            Color stateInk = AvTheme.Unity(AvThemes.Lift((on ? select : AvInk.Dim).ToRgba(), background));
            title.color = enabled ? labelInk : labelInk.WithAlpha(.6f);
            glyph.color = enabled ? stateInk : stateInk.WithAlpha(.6f);
            if (status != null) status.color = glyph.color;
        }

        public static string FormatGridFix(DynamicMap map, GlobalPosition pos)
        {
            string cell = map != null && map.gridLabels != null ? map.gridLabels.GetGridPosition(pos) : "";
            string coords = AvNum.Fixed(pos.x, 0) + " " + AvNum.Fixed(pos.z, 0);
            if (!string.IsNullOrEmpty(cell))
            {
                string major = cell.Length >= 3 ? cell[0].ToString() + cell[2] : cell;
                return major + " · " + coords;
            }
            return coords;
        }

        public static string FormatGridCell(DynamicMap map, GlobalPosition pos)
        {
            string cell = map != null && map.gridLabels != null ? map.gridLabels.GetGridPosition(pos) : "";
            if (string.IsNullOrEmpty(cell)) return "—";
            return cell.Length >= 3 ? cell[0].ToString() + cell[2] : cell;
        }
    }

    internal enum App6Kind : byte { Friendly, Hostile, Neutral, Unknown }

    internal sealed class App6Graphic : MaskableGraphic
    {
        private App6Kind kind = App6Kind.Friendly;
        private float stroke = 1.5f;

        public App6Kind Kind
        {
            get => kind;
            set
            {
                if (kind == value) return;
                kind = value;
                SetVerticesDirty();
            }
        }

        public float StrokeWidth
        {
            get => stroke;
            set
            {
                if (Mathf.Approximately(stroke, value)) return;
                stroke = value;
                SetVerticesDirty();
            }
        }

        public static App6Graphic Make(RectTransform parent, string name, App6Kind initialKind)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(parent, false);
            var graphic = go.AddComponent<App6Graphic>();
            graphic.kind = initialKind;
            graphic.raycastTarget = false;
            return graphic;
        }

        public static Color ColorFor(App6Kind k) => k switch
        {
            App6Kind.Friendly => GlassKit.FriendlyBlue(),
            App6Kind.Hostile => AvInk.State(AvState.Danger),
            App6Kind.Neutral => AvInk.State(AvState.Ready),
            _ => AvInk.State(AvState.Caution),
        };

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            Rect r = GetPixelAdjustedRect();
            if (r.width <= 2f || r.height <= 2f) return;
            float cx = r.center.x, cy = r.center.y;
            float s = Mathf.Max(1f, stroke);
            Color c = color;

            if (kind == App6Kind.Friendly)
            {
                float hw = Mathf.Min(6.5f, r.width * 0.45f), hh = Mathf.Min(4.5f, r.height * 0.35f);
                RectOutline(vh, cx - hw, cy - hh, cx + hw, cy + hh, s, c);
            }
            else if (kind == App6Kind.Hostile)
            {
                float rad = Mathf.Min(6.5f, Mathf.Min(r.width, r.height) * 0.46f);
                DiamondOutline(vh, cx, cy, rad, s, c);
            }
            else if (kind == App6Kind.Neutral)
            {
                float h = Mathf.Min(5f, Mathf.Min(r.width, r.height) * 0.38f);
                RectOutline(vh, cx - h, cy - h, cx + h, cy + h, s, c);
            }
            else
            {
                float rad = Mathf.Min(5f, Mathf.Min(r.width, r.height) * 0.38f);
                DashedOctagon(vh, cx, cy, rad, s, c);
            }
        }

        private static void RectOutline(VertexHelper vh, float x0, float y0, float x1, float y1, float s, Color c)
        {
            AvMesh.Quad(vh, x0, y0, x1, y0 + s, c);
            AvMesh.Quad(vh, x0, y1 - s, x1, y1, c);
            AvMesh.Quad(vh, x0, y0 + s, x0 + s, y1 - s, c);
            AvMesh.Quad(vh, x1 - s, y0 + s, x1, y1 - s, c);
        }

        private static void DiamondOutline(VertexHelper vh, float cx, float cy, float rad, float s, Color c)
        {
            float inner = Mathf.Max(0.5f, rad - s * 1.414f);
            Vector2[] outer =
            {
                new Vector2(cx, cy + rad),
                new Vector2(cx + rad, cy),
                new Vector2(cx, cy - rad),
                new Vector2(cx - rad, cy),
            };
            Vector2[] inside =
            {
                new Vector2(cx, cy + inner),
                new Vector2(cx + inner, cy),
                new Vector2(cx, cy - inner),
                new Vector2(cx - inner, cy),
            };
            for (int i = 0; i < 4; i++)
            {
                int next = (i + 1) & 3;
                int start = vh.currentVertCount;
                vh.AddVert(outer[i], c, Vector4.zero);
                vh.AddVert(outer[next], c, Vector4.zero);
                vh.AddVert(inside[next], c, Vector4.zero);
                vh.AddVert(inside[i], c, Vector4.zero);
                vh.AddTriangle(start, start + 1, start + 2);
                vh.AddTriangle(start, start + 2, start + 3);
            }
        }

        private static void DashedOctagon(VertexHelper vh, float cx, float cy, float rad, float s, Color c)
        {
            const int segments = 8;
            float half = s * 0.5f;
            for (int i = 0; i < segments; i += 2)
            {
                float a0 = i * (2f * Mathf.PI / segments);
                float a1 = (i + 1) * (2f * Mathf.PI / segments);
                Vector2 p0 = new Vector2(cx + Mathf.Cos(a0) * rad, cy + Mathf.Sin(a0) * rad);
                Vector2 p1 = new Vector2(cx + Mathf.Cos(a1) * rad, cy + Mathf.Sin(a1) * rad);
                Vector2 dir = (p1 - p0).normalized;
                Vector2 n = new Vector2(-dir.y, dir.x) * half;
                int start = vh.currentVertCount;
                vh.AddVert(p0 - n, c, Vector4.zero);
                vh.AddVert(p0 + n, c, Vector4.zero);
                vh.AddVert(p1 + n, c, Vector4.zero);
                vh.AddVert(p1 - n, c, Vector4.zero);
                vh.AddTriangle(start, start + 1, start + 2);
                vh.AddTriangle(start, start + 2, start + 3);
            }
        }
    }

    internal sealed class PillSwitch : AvPart
    {
        public const float SwitchW = 34f, SwitchH = 20f;
        private readonly AvFrame track, knob;
        private readonly AvHit hit;
        private bool on, interactable = true, hover;
        private Action onClick;

        public PillSwitch(RectTransform parent, Action clicked)
        {
            onClick = clicked;
            Rect = AvLay.Child(parent, "PillSwitch");
            track = AvFrame.Add(Rect, "Track", default);
            track.Radius = 5f;
            track.Stroke = 1f;
            AvLay.Fill(track.rectTransform);
            knob = AvFrame.Add(Rect, "Knob", default);
            knob.Radius = 3f;
            knob.Stroke = 0f;
            hit = AvHit.On(track);
            hit.Hover = h => { hover = h; Restyle(); };
            hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && interactable) onClick?.Invoke(); };
            Restyle();
        }

        public bool On
        {
            get => on;
            set
            {
                if (on == value) return;
                on = value;
                PlaceKnob();
                Restyle();
            }
        }

        public bool Interactable
        {
            get => interactable;
            set
            {
                if (interactable == value) return;
                interactable = value;
                hit.Interactable = value;
                Restyle();
            }
        }


        public override float Measure(float width) => SwitchH;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            PlaceKnob();
        }

        private void PlaceKnob()
        {
            AvLay.Place(knob.rectTransform, on ? 17f : 3f, 3f, 14f, 14f);
        }

        public override void Restyle()
        {
            Color cy = GlassKit.Select();
            Color trackCol = on ? Color.Lerp(GlassKit.Raised(), cy, hover && interactable ? .24f : .12f)
                : hover && interactable ? GlassKit.Raised() : GlassKit.Sunken();
            if (!interactable) trackCol = trackCol.WithAlpha(trackCol.a * 0.55f);
            Color knobCol = on ? cy : hover && interactable ? AvInk.Ink : AvInk.Dim;
            if (!interactable) knobCol = knobCol.WithAlpha(0.5f);
            track.Paint(trackCol, hover && interactable ? cy.WithAlpha(.55f) : Color.clear);
            knob.Paint(knobCol, Color.clear);
        }
    }

    internal sealed class InlineChip : AvPart
    {
        private readonly AvFrame frame, dot;
        private readonly TMP_Text label;
        private readonly AvHit hit;
        private AvState state = AvState.Inert;
        private bool activeAccent, interactable = true, hover;
        private Action onClick;

        public InlineChip(RectTransform parent, string text = "", Action clicked = null)
        {
            onClick = clicked;
            Rect = AvLay.Child(parent, "InlineChip");
            frame = AvFrame.Add(Rect, "Frame", default);
            frame.Radius = 0f;
            frame.Stroke = 0f;
            AvLay.Fill(frame.rectTransform);
            dot = AvFrame.Add(Rect, "Dot", default);
            dot.Radius = 0f;
            dot.Stroke = 0f;
            label = AvText.Make(Rect, "Label", AvTextRole.Label, text ?? "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(label, false);
            if (clicked != null)
            {
                hit = AvHit.On(frame);
                hit.Hover = h => { hover = h; Restyle(); };
                hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && interactable) onClick?.Invoke(); };
            }
            Restyle();
        }


        public bool Interactable
        {
            get => interactable;
            set
            {
                if (interactable == value) return;
                interactable = value;
                if (hit != null) hit.Interactable = value;
                Restyle();
            }
        }

        public void Set(string text, AvState nextState, bool showDot = true, bool selectedAccent = false)
        {
            bool changed = AvText.Set(label, text ?? "");
            changed |= dot.gameObject.activeSelf != showDot;
            AvLay.Show(dot, showDot);
            if (state != nextState || activeAccent != selectedAccent)
            {
                state = nextState;
                activeAccent = selectedAccent;
                Restyle();
            }
            if (changed) Changed();
        }

        public float PreferredWidth() =>
            (dot.gameObject.activeSelf ? 20f : 10f) + AvText.Width(label) + 10f;

        public override float Measure(float width) => 22f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            bool hasDot = dot.gameObject.activeSelf;
            if (hasDot) AvLay.Place(dot.rectTransform, 8f, (s.H - 6f) * 0.5f, 6f, 6f);
            float tx = hasDot ? 20f : 8f;
            AvLay.Place(label.rectTransform, tx, 0f, Mathf.Max(1f, s.W - tx - 8f), s.H);
        }

        public override void Restyle()
        {
            Color ink;
            Color bg;
            if (activeAccent)
            {
                ink = GlassKit.Select();
                bg = ink.WithAlpha(hover && interactable ? 0.22f : 0.14f);
            }
            else if (state == AvState.Inert)
            {
                ink = AvInk.Dim;
                bg = hover && interactable ? GlassKit.Raised() : GlassKit.Slot();
            }
            else
            {
                ink = AvInk.State(state);
                bg = ink.WithAlpha(hover && interactable ? 0.20f : 0.12f);
            }
            if (!interactable)
            {
                ink = ink.WithAlpha(0.45f);
                bg = bg.WithAlpha(bg.a * 0.5f);
            }
            frame.Paint(bg, Color.clear);
            dot.Paint(ink, Color.clear);
            label.color = ink;
        }
    }

    private readonly struct TaxonomyEntry
    {
        public readonly string Key, Alias;
        public readonly AvIcon Glyph;

        public TaxonomyEntry(string key, AvIcon glyph, string alias = null)
        {
            Key = key;
            Alias = alias;
            Glyph = glyph;
        }
    }

    private static readonly TaxonomyEntry[] CategorySpecs =
    {
        new TaxonomyEntry("FRIENDLY", AvIcon.Shield),
        new TaxonomyEntry("ENEMY", AvIcon.Skull),
        new TaxonomyEntry("AIRCRAFT", AvIcon.Plane),
        new TaxonomyEntry("MISSILES", AvIcon.ArrowUpRight),
        new TaxonomyEntry("GROUND", AvIcon.ChartArrows, alias: "VEHICLES"),
        new TaxonomyEntry("BUILDINGS", AvIcon.BuildingBank),
        new TaxonomyEntry("SHIPS", AvIcon.Flag),
    };

    private static readonly TaxonomyEntry[] VehicleSpecs =
    {
        new TaxonomyEntry("TRUCK", AvIcon.Stack2),
        new TaxonomyEntry("UGV", AvIcon.CurrentLocation),
        new TaxonomyEntry("LCV", AvIcon.Eye),
        new TaxonomyEntry("AFV", AvIcon.Shield),
        new TaxonomyEntry("MBT", AvIcon.ShieldLock),
        new TaxonomyEntry("ART", AvIcon.Target),
        new TaxonomyEntry("AAA", AvIcon.Bolt),
        new TaxonomyEntry("IR SAM", AvIcon.Flame),
        new TaxonomyEntry("R SAM", AvIcon.Antenna),
        new TaxonomyEntry("RADAR", AvIcon.Radar2, alias: "RDR"),
    };

    private static readonly TaxonomyEntry[] BuildingSpecs =
    {
        new TaxonomyEntry("CIVILIAN", AvIcon.User),
        new TaxonomyEntry("INDUSTRY", AvIcon.BuildingBank),
        new TaxonomyEntry("EW RADAR", AvIcon.Radar2, alias: "RDR"),
        new TaxonomyEntry("DEPOT", AvIcon.Database),
        new TaxonomyEntry("HANGAR", AvIcon.Plane),
        new TaxonomyEntry("FORTIFY", AvIcon.Shield),
        new TaxonomyEntry("MUNITIONS", AvIcon.Flame, alias: "AMMO"),
    };

    private static int FindTaxonomy(TaxonomyEntry[] table, string label, int indexFallback = -1)
    {
        if (!string.IsNullOrEmpty(label))
        {
            for (int i = 0; i < table.Length; i++)
                if (label == table[i].Key || label == table[i].Alias) return i;
        }
        return indexFallback >= 0 && indexFallback < table.Length ? indexFallback : -1;
    }

    private static AvIcon CategoryGlyph(string label, AvIcon fallback)
    {
        int i = FindTaxonomy(CategorySpecs, label);
        return i >= 0 ? CategorySpecs[i].Glyph : fallback;
    }

    private static AvIcon VehicleGlyph(string label, int index)
    {
        int i = FindTaxonomy(VehicleSpecs, label, index);
        return i >= 0 ? VehicleSpecs[i].Glyph : AvIcon.Circle;
    }

    private static AvIcon BuildingGlyph(string label, int index)
    {
        int i = FindTaxonomy(BuildingSpecs, label, index);
        return i >= 0 ? BuildingSpecs[i].Glyph : AvIcon.BuildingBank;
    }

    private static string DefinitionClassWord(UnitDefinition def, bool plural, string fallback)
    {
        if (def == null) return fallback;
        switch (def.GetType().Name)
        {
            case "AircraftDefinition": return "AIRCRAFT";
            case "MissileDefinition": return plural ? "MISSILES" : "MISSILE";
            case "VehicleDefinition": return plural ? "VEHICLES" : "VEHICLE";
            case "BuildingDefinition": return plural ? "BUILDINGS" : "STRUCTURE";
            case "ShipDefinition": return plural ? "SHIPS" : "SHIP";
            default: return fallback;
        }
    }
}
