using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The part of the stock page rebuild that holds the HUD page: pick the HUD mode and choose which contact categories,
/// ground vehicle types and structures get HUD markers.
/// </summary>
internal static partial class VanillaMfdRebuild
{
    private sealed class HudPresenter : Presenter
    {
        private readonly HUDOptions hud;
        private HudPriority priority;

        public HudPresenter(MFDScreen screen, HUDOptions hud) : base(screen, VanillaMfdPanelId.Hud)
        {
            this.hud = hud;
        }

        protected override (AvIcon Icon, string Label)[] TabItems => Array.Empty<(AvIcon, string)>();

        protected override void BuildContent()
        {
            priority = new HudPriority(CreatePage(), RequestRefresh, hud);
        }

        protected override void RefreshContent() => priority.Refresh();

        protected override string AmbientStatus() => "";
    }

    private sealed class HudPriority
    {
        private static readonly string[] ModeLabels = { MfdStrings.Display.Nav, MfdStrings.Display.Gun, MfdStrings.Display.A2a, MfdStrings.Display.A2g, MfdStrings.Display.Ew, MfdStrings.Display.Log };

        private static readonly (string Name, AvIcon Glyph)[] GateSpecs =
        {
            (MfdStrings.Display.Friendly, AvIcon.User),
            (MfdStrings.Display.Hostile, AvIcon.Target),
            (MfdStrings.Display.Air, AvIcon.Plane),
            (MfdStrings.Display.Missiles, AvIcon.Missile),
            (MfdStrings.Display.Ground, AvIcon.Shield),
            (MfdStrings.Display.Bases, AvIcon.BuildingBank),
        };

        private readonly Action changed;
        private readonly Dictionary<HUDOptions_ToggleButton, string> labels = new Dictionary<HUDOptions_ToggleButton, string>();
        private readonly List<AvPart> ownedParts = new List<AvPart>(12);
        private readonly AvSection gateSection, vehicleSection, buildingSection;
        private int lastGateCount = -1, lastGateTotal = -1;
        private readonly AvSegmented modeStrip;
        private readonly GateTileGrid gateGrid;
        private readonly PillToggleStrip vehPills, bldPills;
        private readonly AvControl vehAll, vehClear, bldAll, bldClear;
        private readonly HUDOptions sourceOptions;
        private HUDOptions cachedOptions;

        public HudPriority(AvFlow page, Action changed, HUDOptions source = null)
        {
            this.changed = changed;
            sourceOptions = source;

            Track(page.Section(AvIcon.Focus2, MfdStrings.Display.HudMode, ""));
            modeStrip = Track(page.Add(AvSegmented.Strip(page.Content, ModeLabels, CurrentModeIndex, SelectMode)));
            AvTip.Set(modeStrip.Rect, MfdStrings.Chrome.HudTipMode);

            gateSection = Track(page.Section(AvIcon.Filter, MfdStrings.Display.Gates, ""));
            gateGrid = Track(page.Add(new GateTileGrid(page.Content, ToggleGate)));

            vehicleSection = Track(page.Section(AvIcon.ChartArrows, MfdStrings.Display.GroundTypes, ""));
            AvButtons vbar = Track(page.Buttons(
                new AvControl.Spec(MfdStrings.Display.All, () => SetTypes(false, _ => true), AvButtonStyle.Default, AvIcon.CircleCheck),
                new AvControl.Spec(MfdStrings.Display.AirDef, () => SetTypes(false, Only(6, 7, 8, 9)), AvButtonStyle.Default, AvIcon.Radar2),
                new AvControl.Spec(MfdStrings.Display.Armor, () => SetTypes(false, Only(2, 3, 4)), AvButtonStyle.Default, AvIcon.Shield),
                new AvControl.Spec(MfdStrings.Display.Clear, () => SetTypes(false, _ => false), AvButtonStyle.Default, AvIcon.Eraser)));
            vehAll = vbar.Controls[0];
            AvTip.Set(vbar.Controls[1].Rect, MfdStrings.Chrome.HudTipAirDef);
            AvTip.Set(vbar.Controls[2].Rect, MfdStrings.Chrome.HudTipArmor);
            vehClear = vbar.Controls[3];
            AvTip.Set(vehAll.Rect, MfdStrings.Tips.HudAll);
            AvTip.Set(vehClear.Rect, MfdStrings.Tips.HudClear);
            vehPills = Track(page.Add(new PillToggleStrip(page.Content, i => ToggleType(false, i), page.RequestRelayout)));

            buildingSection = Track(page.Section(AvIcon.BuildingBank, MfdStrings.Display.StructureTypes, ""));
            AvButtons bbar = Track(page.Buttons(
                new AvControl.Spec(MfdStrings.Display.All, () => SetTypes(true, _ => true), AvButtonStyle.Default, AvIcon.CircleCheck),
                new AvControl.Spec(MfdStrings.Display.Strike, () => SetTypes(true, Only(2, 3, 4, 6)), AvButtonStyle.Default, AvIcon.Target),
                new AvControl.Spec(MfdStrings.Display.Military, () => SetTypes(true, Only(1, 2, 3, 4, 5, 6)), AvButtonStyle.Default, AvIcon.Shield),
                new AvControl.Spec(MfdStrings.Display.Clear, () => SetTypes(true, _ => false), AvButtonStyle.Default, AvIcon.Eraser)));
            bldAll = bbar.Controls[0];
            AvTip.Set(bbar.Controls[1].Rect, MfdStrings.Chrome.HudTipStrike);
            AvTip.Set(bbar.Controls[2].Rect, MfdStrings.Chrome.HudTipMilitary);
            bldClear = bbar.Controls[3];
            AvTip.Set(bldAll.Rect, MfdStrings.Tips.HudAll);
            AvTip.Set(bldClear.Rect, MfdStrings.Tips.HudClear);
            bldPills = Track(page.Add(new PillToggleStrip(page.Content, i => ToggleType(true, i), page.RequestRelayout)));
        }

        private T Track<T>(T part) where T : AvPart
        {
            ownedParts.Add(part);
            return part;
        }

        private HUDOptions Options => sourceOptions != null ? sourceOptions : SceneSingleton<HUDOptions>.i;

        private static bool Ready(HUDOptions o) => o != null && o.listModes != null && o.listCategories != null &&
                                                    o.listVehicleTypes != null && o.listBuildingTypes != null;

        private static Func<int, bool> Only(params int[] indices) => new HashSet<int>(indices).Contains;

        private int CurrentModeIndex()
        {
            HUDOptions o = cachedOptions != null ? cachedOptions : Options;
            if (!Ready(o)) return -1;
            int count = Mathf.Min(ModeLabels.Length, o.listModes.Count);
            for (int i = 0; i < count; i++)
                if (o.listModes[i] != null && o.listModes[i].status) return i;
            return Mathf.Clamp((int)o.currentMode, 0, ModeLabels.Length - 1);
        }

        public void Refresh()
        {
            HUDOptions o = Options;
            bool ready = Ready(o);
            cachedOptions = o;
            for (int i = 0; i < modeStrip.Options.Length; i++) modeStrip.Options[i].Interactable = ready;
            gateGrid.SetInteractable(ready);
            vehPills.SetInteractable(ready);
            bldPills.SetInteractable(ready);
            if (!ready)
            {
                gateSection.SetCaption("");
                lastGateCount = -1;
                gateGrid.Bind(null);
                vehPills.Clear();
                bldPills.Clear();
                vehAll.Interactable = vehClear.Interactable = false;
                bldAll.Interactable = bldClear.Interactable = false;
                modeStrip.Refresh();
                return;
            }

            modeStrip.Refresh();
            gateGrid.Bind(o.listCategories);
            // The native category list can also include entries with no tile on this panel.
            int total = Mathf.Min(GateSpecs.Length, o.listCategories.Count);
            int open = 0;
            for (int i = 0; i < total; i++)
                if (o.listCategories[i] != null && o.listCategories[i].maximized) open++;
            if (lastGateCount != open || lastGateTotal != total)
            {
                lastGateCount = open;
                lastGateTotal = total;
                gateSection.SetCaption(open + "/" + lastGateTotal);
            }
            vehPills.Bind(o.listVehicleTypes, LabelFor);
            bldPills.Bind(o.listBuildingTypes, LabelFor);

            BindTypeSummary(o.listVehicleTypes, vehicleSection, vehAll, vehClear);
            BindTypeSummary(o.listBuildingTypes, buildingSection, bldAll, bldClear);
        }


        private static void BindTypeSummary(
            List<HUDOptions_ToggleButton> list, AvSection section,
            AvControl allBtn, AvControl clearBtn)
        {
            int count = CountEnabled(list, static b => b != null && b.status);
            section.SetCaption(count + "/" + list.Count);
            allBtn.Interactable = count < list.Count;
            clearBtn.Interactable = count > 0;
        }

        private void SelectMode(int index)
        {
            HUDOptions o = Options;
            if (!Ready(o) || index < 0 || index >= o.listModes.Count || o.listModes[index] == null) return;
            o.ToggleButtons(o.listModes[index]);
            if (index < 6) o.currentMode = (HUDOptions.HUDMode)index;
            Persist(o);
        }

        private void ToggleGate(int index)
        {
            HUDOptions o = Options;
            if (!Ready(o) || index < 0 || index >= o.listCategories.Count || o.listCategories[index] == null) return;
            o.listCategories[index].Set(!o.listCategories[index].maximized);
            Persist(o);
        }

        private void ToggleType(bool build, int index)
        {
            HUDOptions o = Options;
            if (!Ready(o)) return;
            List<HUDOptions_ToggleButton> list = build ? o.listBuildingTypes : o.listVehicleTypes;
            if (index < 0 || index >= list.Count || list[index] == null) return;
            list[index].Set(!list[index].status);
            Persist(o);
        }

        private void SetTypes(bool build, Func<int, bool> on)
        {
            HUDOptions o = Options;
            if (!Ready(o)) return;
            List<HUDOptions_ToggleButton> list = build ? o.listBuildingTypes : o.listVehicleTypes;
            for (int i = 0; i < list.Count; i++) if (list[i] != null) list[i].Set(on(i));
            Persist(o);
        }

        private void Persist(HUDOptions o)
        {
            o.SaveSettings();
            o.NeedUpdateIcons();
            changed();
        }

        private string LabelFor(HUDOptions_ToggleButton source, string fallback)
        {
            if (source == null) return fallback;
            if (!labels.TryGetValue(source, out string label))
            {
                label = NativeLabel(source, fallback);
                labels.Add(source, label);
            }
            return label;
        }

        private sealed class GateTileGrid : AvPart
        {
            private static readonly int Count = GateSpecs.Length;
            private static int Columns(float width) => width >= 300f ? 2 : 1;
            private const float TileH = 38f, Gap = 5f;
            private readonly AvFrame[] frames = new AvFrame[Count];
            private readonly TMP_Text[] icons = new TMP_Text[Count];
            private readonly TMP_Text[] titles = new TMP_Text[Count];
            private readonly TMP_Text[] subs = new TMP_Text[Count];
            private readonly AvHit[] hits = new AvHit[Count];
            private readonly bool[] lit = new bool[Count];
            private readonly bool[] hovered = new bool[Count];
            private bool interactable = true;

            public GateTileGrid(RectTransform parent, Action<int> onClick)
            {
                Rect = AvLay.Child(parent, "GateTiles");
                for (int i = 0; i < Count; i++)
                {
                    int idx = i;
                    RectTransform cell = AvLay.Child(Rect, "Gate " + i);
                    AvTip.Set(cell, MfdStrings.Chrome.HudTipGateToggle);
                    AvFrame f = AvFrame.Add(cell, "Frame", default);
                    f.Radius = 0f; f.Stroke = 0f; f.Bracket = 0f;
                    AvLay.Fill(f.rectTransform);
                    frames[i] = f;
                    icons[i] = AvIcons.Make(cell, GateSpecs[i].Glyph, 18f, Color.white);
                    titles[i] = AvText.Make(cell, "Title", AvTextRole.Head, GateSpecs[i].Name);
                    subs[i] = AvText.Make(cell, "Sub", AvTextRole.Label, MfdStrings.Display.Icon);
                    AvText.Fit(titles[i], true);
                    AvText.Fit(subs[i], false);
                    AvHit hit = AvHit.On(f);
                    hit.Hover = h => { hovered[idx] = h; PaintTile(idx); };
                    hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && interactable) onClick?.Invoke(idx); };
                    hits[i] = hit;
                }
                Restyle();
            }

            public void SetInteractable(bool value)
            {
                if (interactable == value) return;
                interactable = value;
                for (int i = 0; i < Count; i++) hits[i].Interactable = value;
                Restyle();
            }

            public void Bind(List<HUDOptions_Category> categories)
            {
                bool off = !interactable || categories == null;
                for (int i = 0; i < Count; i++)
                {
                    bool on = !off && i < categories.Count && categories[i] != null && categories[i].maximized;
                    string label = off ? MfdStrings.Display.Off : on ? MfdStrings.Display.Full : MfdStrings.Display.Icon;
                    AvText.Set(subs[i], label);
                    if (lit[i] == on) continue;
                    lit[i] = on;
                    PaintTile(i);
                }
            }

            public override float Measure(float width)
            {
                int rows = Mathf.CeilToInt(Count / (float)Columns(width));
                return rows * (TileH + Gap) - Gap;
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                int columns = Columns(s.W);
                float w = AvFlowMath.ColumnWidth(s.W, columns, Gap);
                for (int i = 0; i < Count; i++)
                {
                    float x = (i % columns) * (w + Gap), y = (i / columns) * (TileH + Gap);
                    RectTransform cell = (RectTransform)frames[i].transform.parent;
                    AvLay.Place(cell, x, y, w, TileH);
                    AvLay.Place(icons[i], 9f, (TileH - 18f) * 0.5f, 18f, 18f);
                    AvLay.Place(titles[i], 34f, 0f, Mathf.Max(1f, w - 100f), TileH);
                    subs[i].alignment = TextAlignmentOptions.MidlineRight;
                    AvLay.Place(subs[i], w - 60f, 0f, 54f, TileH);
                }
            }

            private void PaintTile(int i) =>
                GlassKit.Toggle(frames[i], titles[i], icons[i], lit[i], hovered[i], interactable, subs[i]);

            public override void Restyle()
            {
                for (int i = 0; i < Count; i++) PaintTile(i);
            }
        }

        private sealed class PillToggleStrip : AvPart
        {
            private const int MaxPills = 24;
            private const float PillH = 32f, Gap = 5f, PadX = 10f, IconSize = 16f, LabelStartX = PadX + IconSize + 5f;
            private readonly Action<int> onToggle;
            private readonly Action relayout;
            private readonly PillItem[] pills = new PillItem[MaxPills];
            private readonly float[] pillWidths = new float[MaxPills];
            private readonly TMP_FontAsset[] measuredFonts = new TMP_FontAsset[MaxPills];
            private readonly bool[] measuredActive = new bool[MaxPills];
            private int activeCount, lastRows = -1;
            private float lastMeasureWidth = -1f;
            private bool interactable = true;

            private sealed class PillItem
            {
                public RectTransform Root;
                public AvFrame Frame;
                public TMP_Text Icon, Label;
                public AvHit Hit;
                public bool Lit, Hovered;
            }

            public PillToggleStrip(RectTransform parent, Action<int> onToggle, Action relayout)
            {
                this.onToggle = onToggle;
                this.relayout = relayout;
                Rect = AvLay.Child(parent, "PillStrip");
                for (int i = 0; i < MaxPills; i++)
                {
                    int idx = i;
                    RectTransform r = AvLay.Child(Rect, "Pill " + i);
                    AvFrame f = AvFrame.Add(r, "Frame", default);
                    AvTip.Set(f.rectTransform, MfdStrings.Tips.HudType);
                    f.Radius = 0f; f.Stroke = 1f; f.Bracket = 0f;
                    AvLay.Fill(f.rectTransform);
                    TMP_Text icon = AvIcons.Make(r, AvIcon.Circle, IconSize, AvInk.Muted);
                    TMP_Text label = AvText.Make(r, "Label", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
                    AvText.Fit(label, true);
                    PillItem item = new PillItem { Root = r, Frame = f, Icon = icon, Label = label };
                    AvHit hit = AvHit.On(f);
                    hit.Hover = h => { item.Hovered = h; PaintPill(item); };
                    hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && interactable) this.onToggle?.Invoke(idx); };
                    item.Hit = hit;
                    pills[i] = item;
                    AvLay.Show(r, false);
                }
            }

            public void SetInteractable(bool value)
            {
                if (interactable == value) return;
                interactable = value;
                for (int i = 0; i < MaxPills; i++) pills[i].Hit.Interactable = value;
                Restyle();
            }

            public void Clear()
            {
                int prev = activeCount;
                activeCount = 0;
                for (int i = 0; i < MaxPills; i++) AvLay.Show(pills[i].Root, false);
                if (prev != 0) { lastRows = -1; relayout?.Invoke(); }
            }

            public void Bind(
                List<HUDOptions_ToggleButton> source,
                Func<HUDOptions_ToggleButton, string, string> labelFn)
            {
                int prevCount = activeCount;
                activeCount = source == null ? 0 : Mathf.Min(source.Count, MaxPills);
                bool widthChanged = false;
                for (int i = 0; i < MaxPills; i++)
                {
                    PillItem item = pills[i];
                    bool active = i < activeCount;
                    AvLay.Show(item.Root, active);
                    if (!active) continue;
                    HUDOptions_ToggleButton btn = source[i];
                    string text = labelFn(btn, MfdStrings.Chrome.HudTypeFallback);
                    bool lit = btn != null && btn.status;
                    bool textChanged = AvText.Set(item.Label, text);
                    bool activeNow = item.Label.isActiveAndEnabled;
                    if (textChanged || pillWidths[i] <= 0f ||
                        !ReferenceEquals(measuredFonts[i], item.Label.font) ||
                        (!measuredActive[i] && activeNow))
                    {
                        float prefW = Mathf.Ceil(item.Label.GetPreferredValues(text, 100000f, PillH).x);
                        pillWidths[i] = Mathf.Ceil(LabelStartX + prefW + PadX + 4f);
                        measuredFonts[i] = item.Label.font;
                        measuredActive[i] = activeNow;
                        widthChanged = true;
                    }
                    bool repaint = textChanged || i >= prevCount || item.Lit != lit;
                    if (item.Lit != lit)
                    {
                        item.Lit = lit;
                        AvIcons.Set(item.Icon, lit ? AvIcon.Check : AvIcon.Circle, IconSize);
                    }
                    if (repaint) PaintPill(item);
                }
                int rows = CountRows(lastMeasureWidth > 0f ? lastMeasureWidth : AvTokens.PanelWidth - 2f * AvGridTokens.Pad);
                if (prevCount != activeCount || widthChanged || rows != lastRows)
                {
                    lastRows = rows;
                    relayout?.Invoke();
                }
            }

            private int CountRows(float width)
            {
                if (activeCount == 0) return 0;
                float widest = 56f;
                for (int i = 0; i < activeCount; i++) widest = Mathf.Max(widest, pillWidths[i]);
                int capacity = Mathf.Max(1, Mathf.FloorToInt((width + Gap) / (widest + Gap)));
                return (activeCount + capacity - 1) / capacity;
            }

            public override float Measure(float width)
            {
                lastMeasureWidth = width;
                int rows = CountRows(width);
                return rows == 0 ? 0f : rows * PillH + (rows - 1) * Gap;
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                int rows = CountRows(s.W);
                if (rows == 0) return;
                // Balance both rows instead of leaving a single type stranded on its own.
                int columns = (activeCount + rows - 1) / rows;
                float w = AvFlowMath.ColumnWidth(s.W, columns, Gap);
                for (int i = 0; i < activeCount; i++)
                {
                    float x = (i % columns) * (w + Gap), y = (i / columns) * (PillH + Gap);
                    PillItem item = pills[i];
                    AvLay.Place(item.Root, x, y, w, PillH);
                    AvLay.Place(item.Icon, PadX, (PillH - IconSize) * 0.5f, IconSize, IconSize);
                    AvLay.Place(item.Label, LabelStartX, 0f, Mathf.Max(16f, w - LabelStartX - PadX), PillH);
                }
            }

            private void PaintPill(PillItem item) =>
                GlassKit.Toggle(item.Frame, item.Label, item.Icon, item.Lit, item.Hovered, interactable);

            public override void Restyle()
            {
                for (int i = 0; i < activeCount; i++) PaintPill(pills[i]);
            }
        }
    }
}
