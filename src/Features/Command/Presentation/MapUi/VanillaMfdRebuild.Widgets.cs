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
    private sealed class ChoiceRow
    {
        private readonly AvControl[] controls;
        private readonly Func<int> get;

        public ChoiceRow(AvFlow page, string[] labels, Func<int> get, Action<int> set)
        {
            this.get = get;
            var specs = new AvControl.Spec[labels.Length];
            for (int i = 0; i < specs.Length; i++)
            {
                int index = i;
                specs[i] = new AvControl.Spec(labels[i], () => { set(index); Refresh(); }, AvButtonStyle.Tab);
            }
            controls = page.Buttons(specs).Controls;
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
        private TMP_Text title, sub, stateWord;
        private Func<bool> get;
        private Action<bool> set;
        private string onWord, offWord;
        private bool on, hover, interactable = true, hasIcon, tile, styledOnce, hasGlyph;
        private AvIcon lastGlyph;
        private string lastHelp;
        private TMP_Text glyph;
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
            c.frame = AvFrame.Add(c.Rect, "Frame", AvChamfer.Diagonal(5f)); AvLay.Fill(c.frame.rectTransform);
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

        public bool SetTitle(string titleText, string subText)
        {
            string nextTitle = titleText ?? "";
            string nextSub = subText ?? "";
            bool changed = false;
            if (!string.Equals(title.text, nextTitle, StringComparison.Ordinal)) { title.text = nextTitle; changed = true; }
            if (!string.Equals(sub.text, nextSub, StringComparison.Ordinal)) { sub.text = nextSub; changed = true; }
            return changed;
        }

        public bool SetGlyph(AvIcon icon)
        {
            if (glyph == null || (hasGlyph && lastGlyph == icon)) return false;
            hasGlyph = true;
            lastGlyph = icon;
            if (icon == AvIcon.None) glyph.text = "";
            else AvIcons.Set(glyph, icon, TileIcon);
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
            string nextWord = now ? onWord : offWord;
            bool stateChanged = now != on;
            if (stateChanged) { on = now; if (on) fx.Play(AvFxKind.Shine, 0.4f); }
            if (!string.Equals(stateWord.text, nextWord, StringComparison.Ordinal)) stateWord.text = nextWord;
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
            AvLay.Place(title.rectTransform, x, y0, textW, th);
            AvLay.Place(sub.rectTransform, x, y0 + th + 2f, textW, sh);
            AvLay.Place(stateWord.rectTransform, s.W - PadX - StateW, y0, StateW, 16f);
        }

        private void PlaceTile(AvSlot s)
        {
            AvLay.Place(led.rectTransform, PadX, 12f, Led, Led);
            float gx = PadX + Led + 8f;
            if (hasIcon) AvLay.Place(icon.rectTransform, gx, 6f, TileIcon, TileIcon);
            else AvLay.Place(glyph.rectTransform, gx, 6f, TileIcon, TileIcon);
            glyph.gameObject.SetActive(!hasIcon);
            AvLay.Place(stateWord.rectTransform, s.W - PadX - StateW, 8f, StateW, 16f);
            sub.gameObject.SetActive(false);
            float tw = s.W - 2f * PadX, th = Mathf.Min(AvText.Height(title, tw), Mathf.Max(16f, s.H - 34f));
            AvLay.Place(title.rectTransform, PadX, 32f, tw, th);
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

    private static AvIcon CategoryGlyph(string label, AvIcon fallback)
    {
        switch (label)
        {
            case "FRIENDLY": return AvIcon.Shield;
            case "ENEMY": return AvIcon.Skull;
            case "AIRCRAFT": return AvIcon.Plane;
            case "MISSILES": return AvIcon.ArrowUpRight;
            case "GROUND":
            case "VEHICLES": return AvIcon.ChartArrows;
            case "BUILDINGS": return AvIcon.BuildingBank;
            case "SHIPS": return AvIcon.Flag;
            default: return fallback;
        }
    }

    private static readonly string[] VehicleFallback =
        { "TRUCK", "UGV", "LCV", "AFV", "MBT", "ART", "AAA", "IR SAM", "R SAM", "RADAR" };

    private static readonly string[] BuildingFallback =
        { "CIVILIAN", "INDUSTRY", "EW RADAR", "DEPOT", "HANGAR", "FORTIFY", "MUNITIONS" };

    private static AvIcon VehicleGlyph(string label, int index)
    {
        if (string.IsNullOrEmpty(label) && index >= 0 && index < VehicleFallback.Length) label = VehicleFallback[index];
        switch (label)
        {
            case "TRUCK": return AvIcon.Stack2;
            case "UGV": return AvIcon.CurrentLocation;
            case "LCV": return AvIcon.Eye;
            case "AFV": return AvIcon.Shield;
            case "MBT": return AvIcon.ShieldLock;
            case "ART": return AvIcon.Target;
            case "AAA": return AvIcon.Bolt;
            case "IR SAM": return AvIcon.Flame;
            case "R SAM": return AvIcon.Antenna;
            case "RDR":
            case "RADAR": return AvIcon.Radar2;
            default: return AvIcon.Circle;
        }
    }

    private static AvIcon BuildingGlyph(string label, int index)
    {
        if (string.IsNullOrEmpty(label) && index >= 0 && index < BuildingFallback.Length) label = BuildingFallback[index];
        switch (label)
        {
            case "CIVILIAN": return AvIcon.User;
            case "INDUSTRY": return AvIcon.BuildingBank;
            case "EW RADAR":
            case "RDR": return AvIcon.Radar2;
            case "DEPOT": return AvIcon.Database;
            case "HANGAR": return AvIcon.Plane;
            case "FORTIFY": return AvIcon.Shield;
            case "MUNITIONS":
            case "AMMO": return AvIcon.Flame;
            default: return AvIcon.BuildingBank;
        }
    }
}
