using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class VanillaMfdRebuild
{
    private sealed class HudPresenter : Presenter
    {
        private readonly HUDOptions hud;
        private HeaderStatusChip chip;
        private AvMetric[] tiles;
        private HudPriority priority;

        public HudPresenter(MFDScreen screen, HUDOptions hud) : base(screen, VanillaMfdPanelId.Hud)
        {
            this.hud = hud;
        }

        protected override (AvIcon Icon, string Label)[] TabItems => Array.Empty<(AvIcon, string)>();

        protected override void BuildContent()
        {
            chip = new HeaderStatusChip(Console.Root);
            chip.Set("SYMBOLOGY", AvState.Ready);
            Console.HeaderRight(chip, 176f);
            tiles = MakeMetrics(Console,
                ("Mode", "Active weapon HUD priority mode."),
                ("Gates", "Open HUD category gates (full-size markers)."),
                ("Types", "Listed ground and structure types for full-size HUD markers."));
            SetMetricIcon(tiles[0], AvIcon.Focus2);
            SetMetricIcon(tiles[1], AvIcon.Filter);
            SetMetricIcon(tiles[2], AvIcon.LayersSubtract);
            foreach (AvMetric t in tiles) t.Set("—", "", 0f, AvState.Inert);

            priority = new HudPriority(CreatePage(), RequestRefresh, hud);
            Console.Orders(0, "Choose a HUD mode, open gates, then tap vehicle or structure pills.");
        }

        private static void SetMetricIcon(AvMetric metric, AvIcon icon)
        {
            if (metric == null || metric.Rect == null) return;
            for (int i = 0; i < metric.Rect.childCount; i++)
            {
                Transform child = metric.Rect.GetChild(i);
                if (child.name.StartsWith("Icon ", StringComparison.Ordinal) &&
                    child.TryGetComponent<TMP_Text>(out var label))
                {
                    AvIcons.Set(label, icon, 18f);
                    return;
                }
            }
        }

        protected override void RefreshContent()
        {
            priority.Refresh();
            chip.EnsureMeasured();
            HUDOptions o = hud != null ? hud : SceneSingleton<HUDOptions>.i;
            if (!HudPriority.IsReady(o))
            {
                chip.Set("STANDBY", AvState.Inert);
                tiles[0].Set("—", "", 0f, AvState.Inert);
                tiles[1].Set("—", "", 0f, AvState.Inert);
                tiles[2].Set("—", "", 0f, AvState.Inert);
                return;
            }

            int gatesOpen = 0;
            int gatesTotal = o.listCategories.Count;
            for (int i = 0; i < gatesTotal; i++)
                if (o.listCategories[i] != null && o.listCategories[i].maximized) gatesOpen++;

            int vehOpen = CountEnabled(o.listVehicleTypes, static b => b != null && b.status);
            int bldOpen = CountEnabled(o.listBuildingTypes, static b => b != null && b.status);
            int typesOpen = vehOpen + bldOpen;
            int typesTotal = o.listVehicleTypes.Count + o.listBuildingTypes.Count;

            chip.Set("SYMBOLOGY", AvState.Ready);
            tiles[0].Set(o.currentMode.ToString(), "", 1f, AvState.Ready);
            tiles[1].Set(gatesOpen + " / " + gatesTotal, "", gatesTotal > 0 ? (float)gatesOpen / gatesTotal : 0f,
                gatesOpen > 0 ? AvState.Info : AvState.Inert);
            tiles[2].Set(typesOpen + " / " + typesTotal, "", typesTotal > 0 ? (float)typesOpen / typesTotal : 0f,
                typesOpen > 0 ? AvState.Ready : AvState.Inert);
        }

        protected override string AmbientStatus() => "Choose a HUD mode, open gates, then tap types";
    }

    private sealed class HeaderStatusChip : AvPart
    {
        private readonly AvFrame pill, dot;
        private readonly TMP_Text text;
        private AvState state;
        private string body = "";
        private bool placed, measuredActive;
        private TMP_FontAsset measuredFont;
        private AvSlot lastSlot;

        public HeaderStatusChip(RectTransform parent)
        {
            Rect = AvLay.Child(parent, "HeaderStatusChip");
            pill = AvFrame.Add(Rect, "Pill", default);
            pill.Radius = 11f; pill.Stroke = 0f; pill.Bracket = 0f;
            dot = AvFrame.Add(Rect, "Dot", default);
            dot.Radius = 3f; dot.Stroke = 0f; dot.Bracket = 0f;
            text = AvText.Make(Rect, "Text", AvTextRole.Label);
            text.overflowMode = TextOverflowModes.Ellipsis;
            Restyle();
        }

        public override float Measure(float width) => 22f;

        public override void Place(AvSlot s)
        {
            base.Place(s);
            lastSlot = s;
            placed = true;
            Arrange();
        }

        public void EnsureMeasured()
        {
            if (!placed) return;
            if (!ReferenceEquals(measuredFont, text.font) || (!measuredActive && text.isActiveAndEnabled))
                Arrange();
        }

        public void Set(string value, AvState nextState)
        {
            string next = value ?? "";
            if (next == body && nextState == state) return;
            body = next;
            state = nextState;
            AvText.Set(text, AvStates.Glyph(nextState) + next);
            if (placed) Arrange();
            Restyle();
        }

        private void Arrange()
        {
            float textW = Mathf.Ceil(text.GetPreferredValues(text.text, 100000f, 22f).x);
            float pillW = Mathf.Min(lastSlot.W, Mathf.Max(52f, 20f + textW + 10f));
            float pillX = lastSlot.W - pillW;
            const float pillH = 22f;
            float pillY = (lastSlot.H - pillH) * 0.5f;
            AvLay.Place(pill.rectTransform, pillX, pillY, pillW, pillH);
            AvLay.Place(dot.rectTransform, pillX + 8f, pillY + (pillH - 6f) * 0.5f, 6f, 6f);
            AvLay.Place(text.rectTransform, pillX + 20f, pillY, Mathf.Max(0f, pillW - 28f), pillH);
            measuredFont = text.font;
            measuredActive = text.isActiveAndEnabled;
        }

        public override void Restyle()
        {
            AvStyle st = AvStyleHost.FuiStyle("chip", state);
            if (state == AvState.Inert)
            {
                Color fill = AvStyleHost.Resolve(st.Background, AvTheme.SurfaceRaised);
                Color ink = AvStyleHost.Resolve(st.Color, AvTheme.Dim);
                pill.Paint(fill, Color.clear);
                dot.Paint(ink, Color.clear);
                text.color = ink;
                return;
            }
            Color stateInk = AvStyleHost.Resolve(st.Color, AvInk.State(state));
            Color stateFill = st.Background.HasValue ? AvStyleHost.Resolve(st.Background, stateInk.WithAlpha(0.12f)) : stateInk.WithAlpha(0.12f);
            pill.Paint(stateFill, Color.clear);
            dot.Paint(stateInk, Color.clear);
            text.color = stateInk;
        }
    }

    private sealed class HudPriority
    {
        private static readonly string[] ModeLabels = { "NAV", "GUN", "A2A", "A2G", "EW", "LOG" };
        private static readonly string[] ModeNotes =
        {
            "NAV: the priority set used with weapon safety on. Tap to switch the HUD to it.",
            "GUN: the priority set used when the active store is a gun. Tap to switch the HUD to it.",
            "A2A: the priority set used for stores rated best against air. Tap to switch the HUD to it.",
            "A2G: the priority set used for stores rated best against surface. Tap to switch the HUD to it.",
            "EW: the priority set used for anti-radar stores. Tap to switch the HUD to it.",
            "LOG: the priority set used for stores with no combat rating. Tap to switch the HUD to it.",
        };

        private static readonly (string Name, AvIcon Glyph, string Note)[] GateSpecs =
        {
            ("Friendly", AvIcon.User, "Gate: friendly contacts. Open gives full-size HUD markers, closed shrinks them to a mark."),
            ("Hostile", AvIcon.Target, "Gate: hostile contacts. Open gives full-size HUD markers, closed shrinks them to a mark."),
            ("Air", AvIcon.Plane, "Gate: airborne tracks. Open gives full-size HUD markers, closed shrinks them to a mark."),
            ("Missiles", AvIcon.Bolt, "Gate: incoming missiles. Open gives full-size HUD markers, closed shrinks them to a mark."),
            ("Ground", AvIcon.Shield, "Gate: ground vehicles. Open gives full-size HUD markers, closed shrinks them to a mark."),
            ("Bases", AvIcon.BuildingBank, "Gate: bases and structures. Open gives full-size HUD markers, closed shrinks them to a mark."),
        };

        private readonly Action changed;
        private readonly Dictionary<HUDOptions_ToggleButton, string> labels = new Dictionary<HUDOptions_ToggleButton, string>();
        private readonly List<AvPart> ownedParts = new List<AvPart>(12);
        private readonly AvSection modeSection, vehicleSection, buildingSection;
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

            modeSection = Track(page.Section(AvIcon.Focus2, "HUD mode", "the set you edit"));
            modeStrip = Track(page.Add(AvSegmented.Strip(page.Content, ModeLabels, CurrentModeIndex, SelectMode)));
            for (int i = 0; i < modeStrip.Options.Length && i < ModeNotes.Length; i++)
                modeStrip.Options[i].Help = ModeNotes[i];

            Track(page.Section(AvIcon.Filter, "Gates", "lit = full marker"));
            gateGrid = Track(page.Add(new GateTileGrid(page.Content, ToggleGate)));

            vehicleSection = Track(page.Section(AvIcon.ChartArrows, "Ground types", "listed = full marker"));
            AvButtons vbar = Track(MakeButtonBar(page,
                new ButtonSpec("All", () => SetTypes(false, _ => true), AvButtonStyle.Default, AvIcon.CircleCheck,
                    "All: draw every vehicle type on the HUD priority list."),
                new ButtonSpec("Air def", () => SetTypes(false, Only(6, 7, 8, 9)), AvButtonStyle.Default, AvIcon.Radar2,
                    "Air defence: keep only AAA, IR SAM, R SAM and RADAR, and switch every other vehicle type off."),
                new ButtonSpec("Armor", () => SetTypes(false, Only(2, 3, 4)), AvButtonStyle.Default, AvIcon.Shield,
                    "Armor: keep only LCV, AFV and MBT, and switch every other vehicle type off."),
                new ButtonSpec("Clear", () => SetTypes(false, _ => false), AvButtonStyle.Quiet, AvIcon.Eraser,
                    "Clear: switch off every vehicle type. The HUD draws no vehicle priority marks.")));
            vehAll = vbar.Controls[0];
            vehClear = vbar.Controls[3];
            vehPills = Track(page.Add(new PillToggleStrip(page.Content, i => ToggleType(false, i), page.RequestRelayout)));

            buildingSection = Track(page.Section(AvIcon.BuildingBank, "Structure types", "listed = full marker"));
            AvButtons bbar = Track(MakeButtonBar(page,
                new ButtonSpec("All", () => SetTypes(true, _ => true), AvButtonStyle.Default, AvIcon.CircleCheck,
                    "All: draw every building type on the HUD priority list, civilians included."),
                new ButtonSpec("Strike", () => SetTypes(true, Only(2, 3, 4, 6)), AvButtonStyle.Default, AvIcon.Target,
                    "Strike: keep only RDR, DEP, HGR and AMMO, the strategic strike targets, and switch the rest off."),
                new ButtonSpec("Military", () => SetTypes(true, Only(1, 2, 3, 4, 5, 6)), AvButtonStyle.Default, AvIcon.Shield,
                    "Military: keep every military installation and switch civilian sites off."),
                new ButtonSpec("Clear", () => SetTypes(true, _ => false), AvButtonStyle.Quiet, AvIcon.Eraser,
                    "Clear: switch off every building type. The HUD draws no building priority marks.")));
            bldAll = bbar.Controls[0];
            bldClear = bbar.Controls[3];
            bldPills = Track(page.Add(new PillToggleStrip(page.Content, i => ToggleType(true, i), page.RequestRelayout)));
        }

        private T Track<T>(T part) where T : AvPart
        {
            ownedParts.Add(part);
            return part;
        }

        public void SetShown(bool shown)
        {
            for (int i = 0; i < ownedParts.Count; i++) ownedParts[i].SetShown(shown);
        }

        private HUDOptions Options => sourceOptions != null ? sourceOptions : SceneSingleton<HUDOptions>.i;

        public static bool IsReady(HUDOptions o) => Ready(o);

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
                modeSection.SetCaption("waiting for the HUD");
                gateGrid.Bind(null);
                vehPills.Clear();
                bldPills.Clear();
                vehAll.Interactable = vehClear.Interactable = false;
                bldAll.Interactable = bldClear.Interactable = false;
                modeStrip.Refresh();
                return;
            }

            modeSection.SetCaption(o.currentMode + " · picked by your weapon · tap to edit another");
            modeStrip.Refresh();
            gateGrid.Bind(o.listCategories);
            vehPills.Bind(o.listVehicleTypes, LabelFor, VehicleNotes);
            bldPills.Bind(o.listBuildingTypes, LabelFor, BuildingNotes);

            BindTypeSummary(o.listVehicleTypes, vehicleSection, o.currentMode, vehAll, vehClear);
            BindTypeSummary(o.listBuildingTypes, buildingSection, o.currentMode, bldAll, bldClear);
        }

        private static string VehicleNotes(int i) => i < VehicleSpecs.Length ? VehicleSpecs[i].HudNote : null;
        private static string BuildingNotes(int i) => i < BuildingSpecs.Length ? BuildingSpecs[i].HudNote : null;

        private static void BindTypeSummary(
            List<HUDOptions_ToggleButton> list, AvSection section, HUDOptions.HUDMode mode,
            AvControl allBtn, AvControl clearBtn)
        {
            int count = CountEnabled(list, static b => b != null && b.status);
            section.SetCaption(count + "/" + list.Count + " listed in " + mode);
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
            private const int Columns = 3, Count = 6;
            private const float TileH = 56f, Gap = 6f;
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
                    AvFrame f = AvFrame.Add(cell, "Frame", default);
                    f.Radius = 4f; f.Stroke = 0f; f.Bracket = 0f;
                    AvLay.Fill(f.rectTransform);
                    frames[i] = f;
                    icons[i] = AvIcons.Make(cell, GateSpecs[i].Glyph, 18f, Color.white);
                    titles[i] = AvText.Make(cell, "Title", AvTextRole.Prose, GateSpecs[i].Name, TextAlignmentOptions.Center);
                    subs[i] = AvText.Make(cell, "Sub", AvTextRole.Micro, "Mark only", TextAlignmentOptions.Center);
                    AvText.Fit(titles[i], false);
                    AvText.Fit(subs[i], false);
                    AvHit hit = AvHit.On(f);
                    hit.Hover = h => { hovered[idx] = h; PaintTile(idx); };
                    hit.Click = e => { if (e.button == PointerEventData.InputButton.Left && interactable) onClick?.Invoke(idx); };
                    hits[i] = hit;
                    AvHelpTip.Attach(f.gameObject, GateSpecs[i].Note);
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
                for (int i = 0; i < Count; i++)
                {
                    bool on = categories != null && i < categories.Count && categories[i] != null && categories[i].maximized;
                    if (lit[i] == on) continue;
                    lit[i] = on;
                    subs[i].text = on ? "Full marker" : "Mark only";
                    PaintTile(i);
                }
            }

            public override float Measure(float width) => TileH * 2f + Gap;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float w = AvFlowMath.ColumnWidth(s.W, Columns, Gap);
                for (int i = 0; i < Count; i++)
                {
                    float x = (i % Columns) * (w + Gap), y = (i / Columns) * (TileH + Gap);
                    RectTransform cell = (RectTransform)frames[i].transform.parent;
                    AvLay.Place(cell, x, y, w, TileH);
                    AvLay.Place(icons[i], (w - 20f) * 0.5f, 6f, 20f, 18f);
                    AvLay.Place(titles[i], 6f, 24f, w - 12f, 16f);
                    AvLay.Place(subs[i], 6f, 40f, w - 12f, 14f);
                }
            }

            private void PaintTile(int i)
            {
                bool on = lit[i];
                Color select = GlassKit.Select();
                Color fill = on ? GlassKit.Raised() : hovered[i] && interactable ? GlassKit.Raised() : GlassKit.Card();
                Color border = on ? select.WithAlpha(0.75f) : hovered[i] && interactable ? GlassKit.Frame() : Color.clear;
                frames[i].Stroke = on || (hovered[i] && interactable) ? 1f : 0f;
                if (!interactable) fill = fill.WithAlpha(0.55f);
                frames[i].Paint(fill, border);
                frames[i].SetLeftBar(on ? 3f : 0f, interactable ? select : select.WithAlpha(0.55f));
                frames[i].SetBracket(on ? 3.5f : 0f, (interactable ? select : select.WithAlpha(0.55f)).WithAlpha(on ? 0.72f : 0f));

                Color baseBack = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
                Rgba effBack = Color.Lerp(baseBack, fill, fill.a).ToRgba();
                Color rawInk = on ? AvStyleHost.FuiInk("ink", AvInk.Ink) : AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                Color rawSub = on ? select : AvInk.Dim;
                Color ink = AvTheme.Unity(AvThemes.Lift(rawInk.ToRgba(), effBack));
                Color subCol = AvTheme.Unity(AvThemes.Lift(rawSub.ToRgba(), effBack));
                if (!interactable) { ink = ink.WithAlpha(0.55f); subCol = subCol.WithAlpha(0.55f); }
                icons[i].color = subCol;
                titles[i].color = ink;
                subs[i].color = subCol;
            }

            public override void Restyle()
            {
                for (int i = 0; i < Count; i++) PaintTile(i);
            }
        }

        private sealed class PillToggleStrip : AvPart
        {
            private const int MaxPills = 24;
            private const float PillH = 28f, Gap = 6f, PadX = 10f, IconSize = 14f, LabelStartX = PadX + IconSize + 5f;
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
                    f.Radius = 14f; f.Stroke = 1f; f.Bracket = 0f;
                    AvLay.Fill(f.rectTransform);
                    TMP_Text icon = AvIcons.Make(r, AvIcon.Circle, 13f, AvInk.Muted);
                    TMP_Text label = AvText.Make(r, "Label", AvTextRole.DataSmall, "", TextAlignmentOptions.MidlineLeft);
                    label.overflowMode = TextOverflowModes.Ellipsis;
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
                Func<HUDOptions_ToggleButton, string, string> labelFn,
                Func<int, string> helpFn)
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
                    string text = labelFn(btn, "Type");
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
                        if (textChanged) AvHelpTip.Attach(item.Frame.gameObject, helpFn(i));
                        widthChanged = true;
                    }
                    if (item.Lit != lit)
                    {
                        item.Lit = lit;
                        AvIcons.Set(item.Icon, lit ? AvIcon.Check : AvIcon.Circle, 13f);
                    }
                    PaintPill(item);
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
                int rows = 1;
                float x = 0f;
                for (int i = 0; i < activeCount; i++)
                {
                    float w = Mathf.Min(width, Mathf.Max(56f, pillWidths[i]));
                    if (x > 0f && x + w > width) { rows++; x = 0f; }
                    x += w + Gap;
                }
                return rows;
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
                float x = 0f, y = 0f;
                for (int i = 0; i < activeCount; i++)
                {
                    float w = Mathf.Min(s.W, Mathf.Max(56f, pillWidths[i]));
                    if (x > 0f && x + w > s.W) { x = 0f; y += PillH + Gap; }
                    PillItem item = pills[i];
                    AvLay.Place(item.Root, x, y, w, PillH);
                    AvLay.Place(item.Icon, PadX, (PillH - IconSize) * 0.5f, IconSize, IconSize);
                    AvLay.Place(item.Label, LabelStartX, 0f, Mathf.Max(16f, w - LabelStartX - PadX), PillH);
                    x += w + Gap;
                }
            }

            private void PaintPill(PillItem item)
            {
                Color cy = GlassKit.Select();
                Color fill = item.Lit
                    ? cy.WithAlpha(item.Hovered && interactable ? 0.24f : 0.16f)
                    : item.Hovered && interactable ? GlassKit.Raised() : GlassKit.Card();
                Color border = item.Lit
                    ? cy.WithAlpha(0.60f)
                    : GlassKit.Hairline();
                if (!interactable) { fill = fill.WithAlpha(fill.a * 0.55f); border = border.WithAlpha(border.a * 0.55f); }
                item.Frame.Paint(fill, border);

                Color baseBack = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
                Rgba effBack = Color.Lerp(baseBack, fill, fill.a).ToRgba();
                Color rawInk = item.Lit ? AvStyleHost.FuiInk("ink", AvInk.Ink) : AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                Color rawIc = item.Lit ? cy : AvInk.Dim;
                Color ink = AvTheme.Unity(AvThemes.Lift(rawInk.ToRgba(), effBack));
                Color ic = AvTheme.Unity(AvThemes.Lift(rawIc.ToRgba(), effBack));
                if (!interactable) { ink = ink.WithAlpha(0.55f); ic = ic.WithAlpha(0.55f); }
                item.Label.color = ink;
                item.Icon.color = ic;
            }

            public override void Restyle()
            {
                for (int i = 0; i < activeCount; i++) PaintPill(pills[i]);
            }
        }
    }
}
