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
    private readonly struct ButtonSpec
    {
        public readonly AvControl.Spec Spec;
        public readonly string Help;

        public ButtonSpec(string label, Action onClick, AvButtonStyle style = AvButtonStyle.Default,
            AvIcon icon = AvIcon.None, string help = null)
        {
            Spec = new AvControl.Spec(label, onClick, style, icon);
            Help = help;
        }
    }

    private static AvButtons MakeButtonBar(AvFlow flow, params ButtonSpec[] items)
    {
        var specs = new AvControl.Spec[items.Length];
        for (int i = 0; i < items.Length; i++) specs[i] = items[i].Spec;
        AvButtons bar = flow.Buttons(specs);
        for (int i = 0; i < items.Length; i++)
            if (!string.IsNullOrEmpty(items[i].Help)) bar.Controls[i].Help = items[i].Help;
        return bar;
    }

    private static AvControl[] MakeButtons(AvFlow flow, params ButtonSpec[] items) =>
        MakeButtonBar(flow, items).Controls;

    private static AvMetric[] MakeMetrics(AvConsole console, params (string Label, string Help)[] items)
    {
        var labels = new string[items.Length];
        for (int i = 0; i < items.Length; i++) labels[i] = items[i].Label;
        AvMetric[] result = console.Metrics(labels);
        for (int i = 0; i < result.Length; i++)
            if (!string.IsNullOrEmpty(items[i].Help))
                AvHelpTip.Attach(result[i].Rect.gameObject, items[i].Help);
        return result;
    }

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

        public PillSwitch(RectTransform parent, Action clicked, string help = null)
        {
            onClick = clicked;
            Rect = AvLay.Child(parent, "PillSwitch");
            track = AvFrame.Add(Rect, "Track", default);
            track.Radius = 10f;
            track.Stroke = 0f;
            AvLay.Fill(track.rectTransform);
            knob = AvFrame.Add(Rect, "Knob", default);
            knob.Radius = 7f;
            knob.Stroke = 0f;
            hit = AvHit.On(track);
            hit.Hover = h => { hover = h; Restyle(); };
            hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && interactable) onClick?.Invoke(); };
            if (!string.IsNullOrEmpty(help)) Help = help;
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

        public string Help
        {
            set
            {
                track.raycastTarget = !string.IsNullOrEmpty(value) || onClick != null;
                AvHelpTip.Attach(track.gameObject, value);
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
            Color trackCol = on ? cy.WithAlpha(hover && interactable ? 0.44f : 0.32f)
                : hover && interactable ? GlassKit.Raised() : GlassKit.Slot();
            if (!interactable) trackCol = trackCol.WithAlpha(trackCol.a * 0.55f);
            Color knobCol = on ? cy : AvInk.Muted;
            if (!interactable) knobCol = knobCol.WithAlpha(0.5f);
            track.Paint(trackCol, Color.clear);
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
            frame.Radius = 11f;
            frame.Stroke = 0f;
            AvLay.Fill(frame.rectTransform);
            dot = AvFrame.Add(Rect, "Dot", default);
            dot.Radius = 3f;
            dot.Stroke = 0f;
            label = AvText.Make(Rect, "Label", AvTextRole.Micro, text ?? "", TextAlignmentOptions.MidlineLeft);
            AvText.Fit(label, false);
            if (clicked != null)
            {
                hit = AvHit.On(frame);
                hit.Hover = h => { hover = h; Restyle(); };
                hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && interactable) onClick?.Invoke(); };
            }
            Restyle();
        }

        public string Help
        {
            set
            {
                frame.raycastTarget = !string.IsNullOrEmpty(value) || onClick != null;
                AvHelpTip.Attach(frame.gameObject, value, label);
            }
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
                bg = hover && interactable ? GlassKit.Slot() : GlassKit.Raised();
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
        public readonly string Key, Alias, FilterNote, HudNote;
        public readonly AvIcon Glyph;

        public TaxonomyEntry(string key, AvIcon glyph, string filterNote, string hudNote = null, string alias = null)
        {
            Key = key;
            Alias = alias;
            Glyph = glyph;
            FilterNote = filterNote;
            HudNote = hudNote;
        }
    }

    private static readonly TaxonomyEntry[] CategorySpecs =
    {
        new TaxonomyEntry("FRIENDLY", AvIcon.Shield, "Friendly contacts"),
        new TaxonomyEntry("ENEMY", AvIcon.Skull, "Hostile contacts"),
        new TaxonomyEntry("AIRCRAFT", AvIcon.Plane, "Airborne tracks"),
        new TaxonomyEntry("MISSILES", AvIcon.ArrowUpRight, "Missiles in flight"),
        new TaxonomyEntry("GROUND", AvIcon.ChartArrows, "Vehicles & troops", alias: "VEHICLES"),
        new TaxonomyEntry("BUILDINGS", AvIcon.BuildingBank, "Bases & structures"),
        new TaxonomyEntry("SHIPS", AvIcon.Flag, "Naval contacts"),
    };

    private static readonly TaxonomyEntry[] VehicleSpecs =
    {
        new TaxonomyEntry("TRUCK", AvIcon.Stack2, "Supply trucks", "Supply trucks. Tap to toggle them in the HUD priority list."),
        new TaxonomyEntry("UGV", AvIcon.CurrentLocation, "Unmanned ground", "Unmanned vehicles. Tap to toggle them in the HUD priority list."),
        new TaxonomyEntry("LCV", AvIcon.Eye, "Light combat", "Light combat armor. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("AFV", AvIcon.Shield, "Armored vehicles", "Armored vehicles. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("MBT", AvIcon.ShieldLock, "Main battle tanks", "Heavy tanks. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("ART", AvIcon.Target, "Field artillery", "Field artillery. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("AAA", AvIcon.Bolt, "Anti-air guns", "Anti-air guns. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("IR SAM", AvIcon.Flame, "Heat-seeking SAM", "Heat-seeking SAMs. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("R SAM", AvIcon.Antenna, "Radar-guided SAM", "Radar-guided SAMs. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("RADAR", AvIcon.Radar2, "Search radars", "Search radars. Tap to toggle it in the HUD priority list.", alias: "RDR"),
    };

    private static readonly TaxonomyEntry[] BuildingSpecs =
    {
        new TaxonomyEntry("CIVILIAN", AvIcon.User, null, "Civilian sites. Listed gives them full-size HUD markers; unlisted keeps them minimised."),
        new TaxonomyEntry("INDUSTRY", AvIcon.BuildingBank, null, "Industrial plants. Tap to toggle them in the HUD priority list."),
        new TaxonomyEntry("EW RADAR", AvIcon.Radar2, null, "Early warning radar. Tap to toggle it in the HUD priority list.", alias: "RDR"),
        new TaxonomyEntry("DEPOT", AvIcon.Database, null, "Fuel and supply depots. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("HANGAR", AvIcon.Plane, null, "Hangars and shelters. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("FORTIFY", AvIcon.Shield, null, "Fortifications. Tap to toggle it in the HUD priority list."),
        new TaxonomyEntry("MUNITIONS", AvIcon.Flame, null, "Munitions stores. Tap to toggle it in the HUD priority list.", alias: "AMMO"),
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

    private static string FilterNote(string label)
    {
        int c = FindTaxonomy(CategorySpecs, label);
        if (c >= 0) return CategorySpecs[c].FilterNote;
        int v = FindTaxonomy(VehicleSpecs, label);
        return v >= 0 ? VehicleSpecs[v].FilterNote : null;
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
