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

    private static AvButtons MakeButtonBar(AvFlow page, params ButtonSpec[] items)
    {
        var specs = new AvControl.Spec[items.Length];
        for (int i = 0; i < items.Length; i++) specs[i] = items[i].Spec;
        AvButtons bar = page.Buttons(specs);
        for (int i = 0; i < items.Length; i++)
            if (!string.IsNullOrEmpty(items[i].Help)) bar.Controls[i].Help = items[i].Help;
        return bar;
    }

    private static AvControl[] MakeButtons(AvFlow page, params ButtonSpec[] items) =>
        MakeButtonBar(page, items).Controls;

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

    private sealed class ChoiceRow
    {
        private readonly AvControl[] controls;
        private readonly Func<int> get;

        public ChoiceRow(AvFlow page, string[] labels, Func<int> get, Action<int> set, string[] tips = null)
        {
            this.get = get;
            var specs = new AvControl.Spec[labels.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                int index = i;
                specs[i] = new AvControl.Spec(labels[i], () => { set(index); Refresh(); }, AvButtonStyle.Tab);
            }
            controls = page.Buttons(specs).Controls;
            for (int i = 0; tips != null && i < tips.Length && i < controls.Length; i++)
                if (!string.IsNullOrEmpty(tips[i])) controls[i].Help = tips[i];
            Refresh();
        }

        public AvControl this[int index] => controls[index];

        public void Refresh()
        {
            int selected = get();
            for (int i = 0; i < controls.Length; i++) controls[i].Latched = i == selected;
        }
    }

    private sealed class MfdIconCell : AvPart
    {
        private const float PadX = 10f, PadY = 7f, Led = 6f, StateW = 34f, IconSize = 20f, IconGap = 6f, TileIcon = 22f;
        private AvFrame frame;
        private Image led, icon;
        private TMP_Text title, sub, stateWord, glyph;
        private Func<bool> get;
        private Action<bool> set;
        private string onWord, offWord, lastHelp;
        private bool on, hover, interactable = true, hasIcon, tile, styledOnce, hasGlyph;
        private AvIcon lastGlyph;
        private AvFx fx;
        private AvHit hit;

        public Action OnRightClick;

        public string Help
        {
            set
            {
                if (string.Equals(lastHelp, value, StringComparison.Ordinal)) return;
                lastHelp = value;
                AvHelpTip.Attach(frame.gameObject, value);
            }
        }

        public static MfdIconCell Toggle(RectTransform parent, Func<bool> get, Action<bool> set,
            string onWord = "ON", string offWord = "OFF", bool tile = false)
        {
            var c = new MfdIconCell { get = get, set = set, onWord = onWord, offWord = offWord, tile = tile };
            c.Rect = AvLay.Child(parent, "Cell");
            c.frame = AvFrame.Add(c.Rect, "Frame", AvChamfer.Diagonal(5f));
            AvLay.Fill(c.frame.rectTransform);
            c.led = AvLay.Solid(c.Rect, "Led", Color.clear);
            c.icon = AvLay.Solid(c.Rect, "Icon", Color.clear);
            c.icon.preserveAspect = true;
            c.icon.enabled = false;
            c.title = AvText.Make(c.Rect, "Title", AvTextRole.Label, "", TextAlignmentOptions.TopLeft, true);
            c.sub = AvText.Make(c.Rect, "Sub", AvTextRole.ProseSmall, "", TextAlignmentOptions.TopLeft, true);
            c.stateWord = AvText.Make(c.Rect, "State", AvTextRole.DataSmall, "", TextAlignmentOptions.TopRight);
            if (tile)
            {
                c.glyph = AvIcons.Make(c.Rect, AvIcon.None, TileIcon, Color.white);
                AvText.Fit(c.title, true);
            }
            c.fx = AvFx.On(c.frame);
            c.hit = AvHit.On(c.frame);
            c.hit.Hover = h => { if (c.hover != h) { c.hover = h; c.Restyle(); } };
            c.hit.Click = e =>
            {
                if (e.button == PointerEventData.InputButton.Right) { c.OnRightClick?.Invoke(); c.Refresh(); return; }
                if (e.button != PointerEventData.InputButton.Left || c.set == null) return;
                c.set(!c.on); c.Refresh();
            };
            c.Refresh();
            return c;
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

        public bool SetTitle(string titleText, string subText) =>
            AvText.Set(title, titleText) | AvText.Set(sub, subText);

        public bool SetGlyph(AvIcon next)
        {
            if (glyph == null || (hasGlyph && lastGlyph == next)) return false;
            hasGlyph = true;
            lastGlyph = next;
            if (next == AvIcon.None) glyph.text = "";
            else AvIcons.Set(glyph, next, TileIcon);
            return true;
        }

        public bool SetIcon(Sprite sprite)
        {
            bool nextHas = sprite != null;
            if (hasIcon == nextHas && ReferenceEquals(icon.sprite, sprite)) return false;
            hasIcon = nextHas;
            icon.sprite = sprite;
            icon.enabled = hasIcon;
            return true;
        }

        public void Refresh()
        {
            bool now = get != null && get();
            bool stateChanged = now != on;
            if (stateChanged) { on = now; if (on) fx.Play(AvFxKind.Shine, 0.4f); }
            AvText.Set(stateWord, now ? onWord : offWord);
            if (stateChanged || !styledOnce) Restyle();
        }

        public override float Measure(float width)
        {
            if (tile) return 56f;
            float iconW = hasIcon ? IconSize + IconGap : 0f;
            float textW = width - 2f * PadX - Led - 6f - iconW - StateW;
            float h = PadY + AvText.Height(title, textW) + (sub.text.Length > 0 ? 2f + AvText.Height(sub, textW) : 0f) + PadY;
            return Mathf.Max(AvGridTokens.ToolCell, h);
        }

        public override void Place(AvSlot s)
        {
            base.Place(s);
            if (tile) { PlaceTile(s); return; }
            float iconW = hasIcon ? IconSize + IconGap : 0f;
            float x = PadX + Led + 6f + iconW, textW = s.W - x - PadX - StateW;
            float th = AvText.Height(title, textW);
            bool hasSub = sub.text.Length > 0;
            float sh = hasSub ? AvText.Height(sub, textW) : 0f;

            float y0 = hasSub ? PadY : Mathf.Max(PadY - 2f, (s.H - th) * 0.5f);
            AvLay.Place(led.rectTransform, PadX, y0 + 4f, Led, Led);
            if (hasIcon) AvLay.Place(icon.rectTransform, PadX + Led + 6f, (s.H - IconSize) * 0.5f, IconSize, IconSize);
            AvLay.Place(title, x, y0, textW, th);
            AvLay.Place(sub, x, y0 + th + 2f, textW, sh);
            AvLay.Place(stateWord, s.W - PadX - StateW, y0, StateW, 16f);
        }

        private void PlaceTile(AvSlot s)
        {
            AvLay.Place(led.rectTransform, PadX, 12f, Led, Led);
            float gx = PadX + Led + 8f;
            AvLay.Place(hasIcon ? icon.rectTransform : glyph.rectTransform, gx, 6f, TileIcon, TileIcon);
            AvLay.Show(glyph, !hasIcon);
            AvLay.Place(stateWord, s.W - PadX - StateW, 8f, StateW, 16f);
            AvLay.Show(sub, false);
            float tw = s.W - 2f * PadX, th = Mathf.Min(AvText.Height(title, tw), Mathf.Max(16f, s.H - 34f));
            AvLay.Place(title, PadX, 32f, tw, th);
        }

        public override void Restyle()
        {
            styledOnce = true;
            string st = !interactable ? "disabled" : on ? "on" : hover ? "hover" : null;
            AvStyle c = AvStyleHost.FuiStyle("cell", st);
            frame.Paint(AvStyleHost.Resolve(c.Background, AvTheme.SurfaceInert), AvStyleHost.Resolve(c.Border, AvTheme.Hairline));
            title.color = AvStyleHost.Resolve(c.Color, AvTheme.TextPrimary);
            sub.color = AvStyleHost.FuiInk("cell-sub", AvTheme.Dim);
            stateWord.color = AvStyleHost.FuiInk("cell-state", AvTheme.Disabled, on ? "on" : null);
            led.color = AvStyleHost.FuiFill("cell-led", AvTheme.RailInert, on ? "on" : null);
            icon.color = interactable ? Color.white : AvTheme.Disabled;
            if (glyph != null) glyph.color = !interactable ? AvTheme.Disabled : on ? AvStyleHost.Resolve(c.Color, AvTheme.TextPrimary) : AvTheme.Dim;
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
