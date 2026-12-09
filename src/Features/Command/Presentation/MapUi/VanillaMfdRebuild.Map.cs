using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Features.Command.Domain;
using BoscaliSummer.Features.Command.Patches;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class VanillaMfdRebuild
{
    private sealed class MapPresenter : Presenter
    {
        private const int NativeLayerCount = 6, OverlayLayerCount = 5, RoadsLayer = 4, ToolsPage = 0, LayersPage = 1;

        private static readonly (string Name, string Sub, AvIcon Glyph)[] LayerSpecs =
        {
            ("Objectives", "Mission markers", AvIcon.Flag),
            ("Target details", "Target markers", AvIcon.Target),
            ("Jamming", "Jam indicators", AvIcon.WaveSine),
            ("Grid labels", "Grid coordinates", AvIcon.Ruler2),
            ("Pilots", "Pilot icons", AvIcon.User),
            ("Airbases", "Base icons", AvIcon.Plane),
        };

        private static readonly (string Name, string Sub, AvIcon Glyph)[] OverlaySpecs =
        {
            ("Control field", "Sector control", AvIcon.Shield),
            ("Front line", "Control boundary", AvIcon.Line),
            ("Industry", "Factories, depots, ammo dumps", AvIcon.BuildingFactory),
            ("Supply routes", "Depot lines and trucks", AvIcon.Truck),
            ("Roads", "Road network on the relief", AvIcon.Map2),
        };

        private static readonly (string Name, string Note, MapOptions.TooltipType Mode, AvIcon Glyph)[] HoverSpecs =
        {
            ("Off", "No hover tooltip", MapOptions.TooltipType.None, AvIcon.X),
            ("Unit info", "Unit information", MapOptions.TooltipType.Info, AvIcon.InfoCircle),
            ("Ammunition", "Weapon and ammunition", MapOptions.TooltipType.Ammo, AvIcon.Bolt),
            ("Orders", "Current unit orders", MapOptions.TooltipType.Order, AvIcon.ListDetails),
        };

        private static readonly (string Name, string Sub, AvIcon Glyph)[] SizeSpecs =
        {
            ("Small", "Compact", AvIcon.Minimize),
            ("Medium", "Balanced", AvIcon.Circle),
            ("Large", "Full size", AvIcon.Maximize),
        };

        private static readonly (string Label, string Help)[] MetricSpecs =
        {
            ("Cell", "Sector cell: the side of one control-field cell in metres. Cells only coarsen on very large theaters."),
            ("Control", "Control data: live when ground presence feeds the sector control field, no data before either side has ground units."),
            ("Industry", "Industry: factories, depots and ammo dumps your side knows of, both sides, and how many friendly ones have a line to the front."),
            ("Convoys", "Convoys: supply trucks your side knows of, both sides."),
        };

        private static readonly string[] LegendLabels =
            { "Friendly ground", "Hostile ground", "Contested", "Front line", "Industry site", "Supply route" };

        private static readonly string[] RuleNames =
            { "Armed tool", "Move wing", "Waypoint", "A card on the spot" };

        private readonly MapOptions options;
        private AvSection viewSection, selectSection, markSection;
        private AvButtons viewBar, selectBar;
        private AvControl[] markTools, viewTools;
        private AvPart[] plotParts;
        private CursorReadoutPart cursorPart;
        private MarkReadoutPart markReadout;
        private AvNote plotOff, ruleNote;
        private int lastRule = -1, selectedPage, visibleLayers;
        private string lastMarkCaption = "", lastSelCaption = "";

        private LayerTileGrid layers, overlays, hover, sizes;
        private AvControl presetAll, presetNone, presetDefaults, plotInk;
        private AvMetric[] metrics;
        private bool cachedAvailable;
        private readonly Func<int, string> layerLabelFn, layerDetailFn, overlayLabelFn, overlayDetailFn, hoverLabelFn, hoverDetailFn, sizeLabelFn, sizeDetailFn;
        private readonly Func<int, bool> layerSelectedFn, availableFn, overlaySelectedFn, overlayReadyFn, hoverSelectedFn, sizeSelectedFn;
        private readonly Action<int> layerClickFn, overlayClickFn, hoverClickFn, sizeClickFn;

        public MapPresenter(MFDScreen screen, MapOptions options)
            : base(screen, VanillaMfdPanelId.Map)
        {
            this.options = options;
            availableFn = _ => cachedAvailable;
            layerLabelFn = i => LayerSpecs[i].Name;
            layerSelectedFn = i => cachedAvailable && NativeLayer(i);
            layerClickFn = i => { if (ToggleReady()) ToggleNativeLayer(i); RequestRefresh(); };
            layerDetailFn = i => cachedAvailable ? LayerSpecs[i].Name + ": " + LayerSpecs[i].Sub.ToLowerInvariant() + " on the map. Tap to show or hide." : "Map options are not available yet.";
            overlayLabelFn = i => OverlaySpecs[i].Name;
            overlaySelectedFn = i => OverlayReady(i) && OverlayLayer(i);
            overlayClickFn = i => { if (ToggleReady() && OverlayReady(i)) SetOverlayLayer(i, !OverlayLayer(i)); RequestRefresh(); };
            overlayReadyFn = OverlayReady;
            overlayDetailFn = i => OverlayReady(i) ? OverlaySpecs[i].Name + ": " + OverlaySpecs[i].Sub.ToLowerInvariant() + " drawn over the map. Tap to show or hide." : "Waiting for the map and a faction headquarters.";
            hoverLabelFn = i => HoverSpecs[i].Name;
            hoverSelectedFn = i => cachedAvailable && this.options.tooltipType == HoverSpecs[i].Mode;
            hoverClickFn = i => { if (ToggleReady()) this.options.SetToolTipType((int)HoverSpecs[i].Mode); RequestRefresh(); };
            hoverDetailFn = i => cachedAvailable ? "Hover a map unit: " + HoverSpecs[i].Note.ToLowerInvariant() + ". Tap to make it the tooltip." : "Map options are not available yet.";
            sizeLabelFn = i => SizeSpecs[i].Name + " " + AvNum.Percent((60 + 20 * i) / 100f, 0);
            sizeSelectedFn = i => cachedAvailable && Mathf.Approximately(this.options.iconSize, .6f + .2f * i);
            sizeClickFn = i => { if (ToggleReady()) this.options.SetIconSize(i); RequestRefresh(); };
            sizeDetailFn = i => cachedAvailable ? "Draw map symbols at " + AvNum.Percent((60 + 20 * i) / 100f, 0) + " (" + SizeSpecs[i].Sub.ToLowerInvariant() + ")." : "Map options are not available yet.";
        }

        protected override (AvIcon Icon, string Label)[] TabItems => new[]
        {
            (AvIcon.Ruler2, "Tools"),
            (AvIcon.LayersSubtract, "Layers"),
        };

        protected override string[] TabTips { get; } =
        {
            "Tools: marks, the shared plot, the relief camera and selection. Right mouse goes to the first claim.",
            "Layers: the game's map layers, the Boscali overlays, hover readout and symbol size, with the colour legend.",
        };

        private bool Available => options != null && SceneSingleton<DynamicMap>.i != null;
        private static ComMapOverlay Overlay => ComMapOverlay.Active;
        private static LogisticsMapOverlay Logistics => LogisticsMapOverlay.Active;
        private static RoadMapOverlay Roads => RoadMapOverlay.Active;

        protected override void BuildContent()
        {
            cursorPart = new CursorReadoutPart(Console.Root);
            Console.HeaderRight(cursorPart, 176f);
            metrics = MakeMetrics(Console, MetricSpecs);
            BuildTools(CreatePage());
            BuildLayers(CreatePage());
            Console.Orders(ToolsPage, "Arm a Mark or Draw tool here, then right-click the map. Esc puts it down.");
            Console.Orders(LayersPage, "Left-click a tile to show or hide that layer. All on and Hide all act on every layer.");
        }

        protected override void OnPageChanged(int index)
        {
            selectedPage = index;
            RequestRefresh();
        }

        private void BuildTools(AvFlow page)
        {
            markSection = page.Section(AvIcon.Designator, "Mark", "only you");
            var markCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, brackets: false));
            AvFlow mf = markCard.Flow;
            markReadout = mf.Add(new MarkReadoutPart(mf.Content));
            markTools = MakeButtons(mf,
                new ButtonSpec("Range", () => ArmMark(MfdMapInteractions.MarkTool.Range), AvButtonStyle.Toggle, AvIcon.Ruler2,
                    "Range: right-click the map to drop your range mark."),
                new ButtonSpec("Landing zone", () => ArmMark(MfdMapInteractions.MarkTool.Zone), AvButtonStyle.Toggle, AvIcon.Parachute,
                    "Landing zone: right-click the map; every HALO stick and glider you release aims there."),
                new ButtonSpec("Copy fix", () => ArmMark(MfdMapInteractions.MarkTool.Fix), AvButtonStyle.Toggle, AvIcon.Copy,
                    "Copy fix: right-click the map to copy that ground's X and Z to the clipboard."),
                new ButtonSpec("Clear", () => { MfdMapInteractions.ClearMarks(); RequestRefresh(); }, AvButtonStyle.Default, AvIcon.Eraser,
                    "Clear: remove your range mark and your landing zone."));

            plotOff = page.Add(new AvNote(page.Content, "Plot off: Comms is switched off in F1."));
            if (CommsState.PlotScreen.Available) plotParts = CommsState.PlotScreen.Build(page);

            viewSection = page.Section(AvIcon.Focus2, "View", "the relief camera");
            viewBar = MakeButtonBar(page,
                new ButtonSpec("North up", ReliefNavigator.North, AvButtonStyle.Default, AvIcon.CurrentLocation,
                    "North up (click again while North-Up to return to straight top-down view)."),
                new ButtonSpec("Top / 3D", ReliefNavigator.TogglePerspective, AvButtonStyle.Toggle, AvIcon.Eye,
                    "Switch between straight top-down chart view and tilted 3D relief."),
                new ButtonSpec("Fit map", ReliefNavigator.Fit, AvButtonStyle.Default, AvIcon.Maximize,
                    "Fit the whole mission map (Home key). Double-click empty ground to zoom in there."),
                new ButtonSpec("Follow", ReliefNavigator.ToggleFollow, AvButtonStyle.Toggle, AvIcon.Plane,
                    "Follow your aircraft, or drag the map to move freely."),
                new ButtonSpec("WASD", ReliefNavigator.ToggleFly, AvButtonStyle.Toggle, AvIcon.AdjustmentsHorizontal,
                    "Keyboard camera flight: W/A/S/D pan, Q/E turn, R/F tilt while the map is open."));
            viewTools = viewBar.Controls;

            selectSection = page.Section(AvIcon.Target, "Select", "left mouse · Shift boxes in · Ctrl boxes out");
            selectBar = MakeButtonBar(page,
                new ButtonSpec("Frame", MfdMapInteractions.FrameSelection, AvButtonStyle.Default, AvIcon.Focus2,
                    "Frame: centre the map on what is selected."),
                new ButtonSpec("Same type", MfdMapInteractions.SelectSameType, AvButtonStyle.Default, AvIcon.Filter,
                    "Same type: select every visible contact of the first selected one's type and side."),
                new ButtonSpec("Clear", MfdMapInteractions.ClearSelectionTool, AvButtonStyle.Default, AvIcon.Eraser,
                    "Clear: empty the selection, and with it your target list while flying."));

            ruleNote = page.Add(new AvNote(page.Content, ""));
        }

        private void ArmMark(MfdMapInteractions.MarkTool tool)
        {
            MfdMapInteractions.ArmMark(tool);
            RequestRefresh();
        }

        private void RefreshTools()
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            bool cornerChrome = MfdRailPatch.IsApplied;
            viewSection.SetShown(!cornerChrome);
            viewBar.SetShown(!cornerChrome);
            selectSection.SetShown(!cornerChrome);
            selectBar.SetShown(!cornerChrome);
            ruleNote.SetShown(!cornerChrome);

            if (!cornerChrome)
            {
                int rule = map != null ? (int)MfdMapInteractions.RightRule(map) : (int)MapRightClick.Card;
                if (rule != lastRule)
                {
                    lastRule = rule;
                    ruleNote.Set("Right mouse now: " + RuleNames[Mathf.Clamp(rule, 0, RuleNames.Length - 1)]);
                }

                int sel = map != null && map.selectedIcons != null ? map.selectedIcons.Count : 0;
                string selCaption = sel + " selected";
                if (selCaption != lastSelCaption)
                {
                    lastSelCaption = selCaption;
                    selectSection.SetCaption(selCaption + " · Shift boxes in · Ctrl boxes out");
                }

                bool relief = MfdTerrainRelief.IsDrawing;
                viewSection.SetCaption(relief ? (ReliefNavigator.IsTopDown ? "top-down chart" : "tilted 3D relief") : "3D relief off");
                foreach (AvControl c in viewTools) c.Interactable = relief;
                viewTools[1].Latched = relief && !ReliefNavigator.IsTopDown;
                viewTools[3].Latched = ReliefNavigator.Following;
                viewTools[4].Latched = ReliefNavigator.Flying;
            }

            MfdMapInteractions.MarkTool armed = MfdMapInteractions.ArmedMark;
            bool marked = MfdMapInteractions.Mark.HasValue, zoned = MfdMapInteractions.Zoned;
            markTools[0].Latched = armed == MfdMapInteractions.MarkTool.Range;
            markTools[1].Latched = armed == MfdMapInteractions.MarkTool.Zone;
            markTools[2].Latched = armed == MfdMapInteractions.MarkTool.Fix;
            markTools[1].Interactable = MfdMapInteractions.ZoneOffered;
            markTools[3].Interactable = marked || zoned;
            string markCaption = (marked ? "range mark set" : "only you") + (zoned ? " · LZ set" : "");
            if (markCaption != lastMarkCaption)
            {
                lastMarkCaption = markCaption;
                markSection.SetCaption(markCaption);
            }
            markReadout.Sync(map);

            bool plotOn = CommsState.PlotScreen.Available && CommsState.PlotScreen.On;
            plotOff.SetShown(!plotOn);
            for (int i = 0; plotParts != null && i < plotParts.Length; i++) plotParts[i]?.SetShown(plotOn);
            if (plotOn) CommsState.PlotScreen.Refresh();
        }

        private void BuildLayers(AvFlow page)
        {
            page.Section(AvIcon.Filter, "Game layers", "stock map options");
            layers = page.Add(new LayerTileGrid(page.Content, 3, NativeLayerCount,
                i => LayerSpecs[Mathf.Clamp(i, 0, LayerSpecs.Length - 1)].Glyph));

            page.Section(AvIcon.Scale, "Theater overlays", "Boscali plot");
            overlays = page.Add(new LayerTileGrid(page.Content, 3, OverlayLayerCount,
                i => OverlaySpecs[Mathf.Clamp(i, 0, OverlaySpecs.Length - 1)].Glyph));

            AvControl[] presetRow = MakeButtons(page,
                new ButtonSpec("All on", () => SetAllLayers(true), AvButtonStyle.Default, AvIcon.LayersSubtract),
                new ButtonSpec("Hide all", () => SetAllLayers(false), AvButtonStyle.Default, AvIcon.X),
                new ButtonSpec("Defaults", ApplyDefaults, AvButtonStyle.Default, AvIcon.Refresh),
                new ButtonSpec("Plot ink", () =>
                {
                    if (CommsState.PlotScreen.Available && CommsState.PlotScreen.On)
                        CommsState.PlotScreen.ShowOnMap = !CommsState.PlotScreen.ShowOnMap;
                    RequestRefresh();
                }, AvButtonStyle.Toggle, AvIcon.Pencil,
                    "Plot ink: the pings, drawings and text your net team puts on the map. Tap to show or hide."));
            presetAll = presetRow[0];
            presetNone = presetRow[1];
            presetDefaults = presetRow[2];
            plotInk = presetRow[3];

            page.Section(AvIcon.Eye, "Display", "hover readout · symbol scale");
            hover = page.Add(new LayerTileGrid(page.Content, 4, HoverSpecs.Length,
                i => HoverSpecs[Mathf.Clamp(i, 0, HoverSpecs.Length - 1)].Glyph));
            sizes = page.Add(new LayerTileGrid(page.Content, 3, SizeSpecs.Length,
                i => SizeSpecs[Mathf.Clamp(i, 0, SizeSpecs.Length - 1)].Glyph));

            page.Add(new LegendCard(page.Content));
            page.Add(new SymbolKey(page.Content));
        }

        private bool NativeLayer(int index) => index switch
        {
            0 => options.showObjectives,
            1 => options.showTargetInfo,
            2 => options.showJamming,
            3 => options.showGridLabels,
            4 => options.showPilotIcons,
            _ => options.showAirbaseIcon,
        };

        private void ToggleNativeLayer(int index)
        {
            switch (index)
            {
                case 0: options.ToggleShowObjectives(); break;
                case 1: options.ToggleShowTargetInfo(); break;
                case 2: options.ToggleShowJamming(); break;
                case 3: options.ToggleShowGridLabels(); break;
                case 4: options.ToggleShowPilotIcons(); break;
                default: options.ToggleShowAirbaseIcons(); break;
            }
        }

        private bool OverlayLayer(int index) => index switch
        {
            0 => Overlay != null && Overlay.ControlFieldVisible,
            1 => Overlay != null && Overlay.FrontLineVisible,
            2 => Logistics != null && Logistics.IndustryVisible,
            3 => Logistics != null && Logistics.SupplyVisible,
            RoadsLayer => Roads != null && Roads.Visible,
            _ => false,
        };

        private void SetOverlayLayer(int index, bool visible)
        {
            if (index == 0 && Overlay != null) Overlay.SetControlFieldVisible(visible);
            else if (index == 1 && Overlay != null) Overlay.SetFrontLineVisible(visible);
            else if (index == 2 && Logistics != null) Logistics.SetIndustryVisible(visible);
            else if (index == 3 && Logistics != null) Logistics.SetSupplyVisible(visible);
            else if (index == RoadsLayer && Roads != null) Roads.SetVisible(visible);
        }

        private bool OverlayReady(int index) =>
            index < 2 ? Overlay != null && Overlay.LayersAvailable
            : index < 4 ? Logistics != null && Logistics.Available
            : index == RoadsLayer && Roads != null && Roads.Available;

        private void SetAllLayers(bool visible)
        {
            if (Available)
            {
                for (int i = 0; i < NativeLayerCount; i++)
                    if (NativeLayer(i) != visible) ToggleNativeLayer(i);
                for (int i = 0; i < OverlayLayerCount; i++)
                    if (OverlayReady(i) && OverlayLayer(i) != visible) SetOverlayLayer(i, visible);
            }
            RequestRefresh();
        }

        private void ApplyDefaults()
        {
            if (Available)
            {
                for (int i = 0; i < NativeLayerCount; i++)
                    if (!NativeLayer(i)) ToggleNativeLayer(i);
                options.SetToolTipType((int)MapOptions.TooltipType.Info);
                options.SetIconSize(2);
                for (int i = 0; i < OverlayLayerCount; i++)
                    if (i != RoadsLayer && OverlayReady(i) && !OverlayLayer(i)) SetOverlayLayer(i, true);
            }
            RequestRefresh();
        }

        private static Color SideTint(MapSide side) =>
            side == MapSide.Friendly ? AvTheme.RailInfo
            : side == MapSide.Hostile ? AvTheme.RailDanger
            : AvStyleHost.FuiColor("ink", AvTheme.TextPrimary);

        private static Image NewSymbolImage(RectTransform parent, string name, Sprite sprite, Color tint)
        {
            Image image = AvLay.Solid(parent, name, tint);
            image.sprite = sprite;
            image.enabled = sprite != null;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(.5f, .5f);
            return image;
        }

        private sealed class CursorReadoutPart : AvPart
        {
            private readonly TMP_Text caption, fix;

            public CursorReadoutPart(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "CursorReadout");
                caption = AvText.Make(Rect, "Caption", AvTextRole.Micro, "CURSOR", TextAlignmentOptions.Right);
                fix = AvText.Make(Rect, "Fix", AvTextRole.DataStrong, "—", TextAlignmentOptions.Right);
                Restyle();
            }

            public void Sync(DynamicMap map)
            {
                GlobalPosition? cursor = MfdMapInteractions.Cursor;
                fix.text = cursor.HasValue ? GlassKit.FormatGridFix(map, cursor.Value) : "—";
            }

            public override float Measure(float width) => 30f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                AvLay.Place(caption, 0f, 0f, s.W, 13f);
                AvLay.Place(fix, 0f, 13f, s.W, 17f);
            }

            public override void Restyle()
            {
                caption.color = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                fix.color = AvStyleHost.FuiInk("ink", AvInk.Ink);
            }
        }

        private sealed class MarkReadoutPart : AvPart
        {
            private const float RowH = 20f, ReticleSize = 48f;
            private readonly AvVector reticleVector;
            private readonly TMP_Text designatorBadge;
            private readonly TMP_Text[] keys = new TMP_Text[3];
            private readonly TMP_Text[] vals = new TMP_Text[3];
            private readonly Image[] rules = new Image[2];
            private bool lastMarked, reticleInit;
            private int reticleGen = -1;

            public MarkReadoutPart(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "MarkReadout");
                reticleVector = AvVector.Create(Rect, "Reticle", 72);
                designatorBadge = AvIcons.Make(Rect, AvIcon.Designator, 14f, Color.white);
                string[] labels = { "Fix", "Range", "Bearing" };
                for (int i = 0; i < 3; i++)
                {
                    keys[i] = AvText.Make(Rect, "Key " + i, AvTextRole.ProseSmall, labels[i], TextAlignmentOptions.Left);
                    vals[i] = AvText.Make(Rect, "Val " + i, AvTextRole.DataStrong,
                        i == 0 ? "NO FIX" : i == 1 ? "--.- KM" : "---°", TextAlignmentOptions.Right);
                    if (i < 2) rules[i] = AvLay.Solid(Rect, "Rule " + i, GlassKit.Hairline());
                }
                Restyle();
            }

            public void Sync(DynamicMap map)
            {
                GlobalPosition? mark = MfdMapInteractions.Mark;
                bool marked = mark.HasValue;
                if (!reticleInit || marked != lastMarked)
                {
                    lastMarked = marked;
                    reticleInit = true;
                    DrawReticle(force: true);
                }
                if (!marked)
                {
                    vals[0].text = "NO FIX";
                    vals[1].text = "--.- KM";
                    vals[2].text = "---°";
                    return;
                }
                vals[0].text = GlassKit.FormatGridFix(map, mark.Value);
                GlobalPosition? cursor = MfdMapInteractions.Cursor;
                if (cursor.HasValue)
                {
                    float km = MapFix.Range(mark.Value.x, mark.Value.z, cursor.Value.x, cursor.Value.z) / 1000f;
                    int brg = MapFix.Bearing(mark.Value.x, mark.Value.z, cursor.Value.x, cursor.Value.z);
                    vals[1].text = AvNum.Fixed(km, 1) + " km";
                    vals[2].text = brg.ToString("000") + "°";
                }
                else
                {
                    vals[1].text = "--.- KM";
                    vals[2].text = "---°";
                }
            }

            public override float Measure(float width) => RowH * 3f + 4f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                AvLay.Place(designatorBadge.rectTransform, 12f + (ReticleSize - 14f) * 0.5f, (s.H - 14f) * 0.5f, 14f, 14f);
                float padLeft = 12f + ReticleSize + 10f;
                float inner = Mathf.Max(80f, s.W - padLeft - 12f);
                for (int i = 0; i < 3; i++)
                {
                    float y = i * RowH;
                    AvLay.Place(keys[i], padLeft, y, inner * 0.4f, RowH);
                    AvLay.Place(vals[i], padLeft + inner * 0.35f, y, inner * 0.65f, RowH);
                    if (i < 2) AvLay.Place(rules[i].rectTransform, padLeft, y + RowH - 1f, inner, 1f);
                }
                DrawReticle(force: true);
            }

            public override void Restyle()
            {
                Color sub = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                Color ink = AvStyleHost.FuiInk("ink", AvInk.Ink);
                Color hi = GlassKit.Select();
                Color hair = GlassKit.Hairline();
                designatorBadge.color = lastMarked ? hi : sub;
                for (int i = 0; i < 3; i++)
                {
                    keys[i].color = sub;
                    vals[i].color = i == 0 ? hi : ink;
                    if (i < 2) rules[i].color = hair;
                }
                DrawReticle(force: true);
            }

            private void DrawReticle(bool force = false)
            {
                if (reticleVector == null) return;
                int gen = AvStyleHost.FuiGeneration;
                if (!force && reticleGen == gen) return;
                reticleGen = gen;

                Color hi = GlassKit.Select();
                Color hair = GlassKit.Hairline();
                designatorBadge.color = lastMarked ? hi : AvStyleHost.FuiInk("row-sub", AvInk.Dim);

                AvQuadBuffer b = reticleVector.Buffer;
                b.Clear();
                const float cx = 12f + ReticleSize * 0.5f;
                const float cy = 32f;
                Rgba ringCol = (lastMarked ? hi.WithAlpha(0.75f) : hair.WithAlpha(0.55f)).ToRgba();
                Rgba hairCol = hair.WithAlpha(0.45f).ToRgba();

                AvStrokes.Ring(b, cx, cy, 20f, 28, 1.0f, ringCol);
                AvStrokes.DashedRing(b, cx, cy, 12.5f, 12, 0.50f, 0.9f, hairCol);
                AvStrokes.Line(b, cx - 22f, cy, cx - 9f, cy, 1.0f, ringCol);
                AvStrokes.Line(b, cx + 9f, cy, cx + 22f, cy, 1.0f, ringCol);
                AvStrokes.Line(b, cx, cy - 22f, cx, cy - 9f, 1.0f, ringCol);
                AvStrokes.Line(b, cx, cy + 9f, cx, cy + 22f, 1.0f, ringCol);
                AvStrokes.Bracket(b, cx - 23f, cy - 23f, 46f, 46f, 5f, 1.0f, ringCol);
                reticleVector.Commit();
            }
        }

        private sealed class SymbolKey : AvPart
        {
            private const int Columns = 6;
            private const float Pitch = 62f, Inset = 12f, Size = 32f;
            private static readonly (string Label, MapSide Side, MapGlyph Glyph)[] Entries =
            {
                ("Friendly", MapSide.Friendly, MapGlyph.Armor), ("Hostile", MapSide.Hostile, MapGlyph.Armor),
                ("Unknown", MapSide.Neutral, MapGlyph.Armor), ("Aircraft", MapSide.Friendly, MapGlyph.Aircraft),
                ("Armour", MapSide.Friendly, MapGlyph.Armor), ("Light", MapSide.Friendly, MapGlyph.Light),
                ("Supply", MapSide.Friendly, MapGlyph.Supply), ("Artillery", MapSide.Friendly, MapGlyph.Artillery),
                ("Anti-air", MapSide.Friendly, MapGlyph.AntiAir), ("SAM", MapSide.Friendly, MapGlyph.Sam),
                ("Radar", MapSide.Friendly, MapGlyph.Radar), ("Ship", MapSide.Friendly, MapGlyph.Hull),
            };
            private readonly AvFrame frame;
            private readonly Image[] plates = new Image[Entries.Length];
            private readonly Image[] marks = new Image[Entries.Length];
            private readonly TMP_Text[] labels = new TMP_Text[Entries.Length];

            public SymbolKey(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "Symbol Key");
                frame = AvFrame.Add(Rect, "Frame", default);
                frame.Radius = 4f; frame.Stroke = 0f; frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);
                for (int i = 0; i < Entries.Length; i++)
                {
                    plates[i] = NewSymbolImage(Rect, "Plate", null, Color.clear);
                    marks[i] = NewSymbolImage(Rect, "Glyph", MapSymbolAtlas.Glyph(Entries[i].Glyph), SideTint(Entries[i].Side));
                    labels[i] = AvText.Make(Rect, "Label " + i, AvTextRole.Micro, Entries[i].Label, TextAlignmentOptions.Center);
                    AvText.Fit(labels[i], false);
                }
                Restyle();
            }

            public override float Measure(float width) =>
                Mathf.CeilToInt(Entries.Length / (float)Columns) * Pitch + Inset * 2f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float cell = (s.W - Inset * 2f) / Columns;
                int rows = Mathf.CeilToInt(Entries.Length / (float)Columns);
                float pitch = Mathf.Max(Pitch, (s.H - Inset * 2f) / rows);
                float inner = Size / MapSymbology.PlateRatio;
                for (int i = 0; i < Entries.Length; i++)
                {
                    float x = Inset + (i % Columns) * cell, y = Inset + (i / Columns) * pitch;
                    Vector2 pos = new Vector2(x + cell * .5f, -(y + Size * .5f));
                    plates[i].rectTransform.anchoredPosition = marks[i].rectTransform.anchoredPosition = pos;
                    plates[i].rectTransform.sizeDelta = new Vector2(Size, Size);
                    marks[i].rectTransform.sizeDelta = new Vector2(inner, inner);
                    AvLay.Place(labels[i], x, y + Size + 4f, cell, 16f);
                }
            }

            public override void Restyle()
            {
                frame.Stroke = 1f;
                frame.SetBracket(3.5f, GlassKit.Hairline().WithAlpha(0.55f));
                frame.Paint(GlassKit.Card(), GlassKit.Hairline().WithAlpha(0.45f));
                Color ink = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                for (int i = 0; i < Entries.Length; i++)
                {
                    labels[i].color = ink;
                    plates[i].color = marks[i].color = SideTint(Entries[i].Side);
                }
            }
        }

        private sealed class LayerTileGrid : AvPart
        {
            private const float TileH = 46f, Gap = 6f;
            private readonly int columns, capacity;
            private readonly TileItem[] items;
            private int count;
            private Func<int, string> labelFn, detailFn;
            private Func<int, bool> selectedFn, enabledFn;
            private Action<int> clickFn;

            private sealed class TileItem
            {
                public RectTransform Root;
                public AvFrame Frame;
                public TMP_Text Icon, Label;
                public AvGaugeGraphic SegBar;
                public AvHit Hit;
                public bool Lit, Enabled = true, Hovered;
                public string Help = "";
            }

            public LayerTileGrid(RectTransform parent, int columns, int capacity, Func<int, AvIcon> glyphFn)
            {
                this.columns = Mathf.Max(1, columns);
                this.capacity = Mathf.Max(1, capacity);
                Rect = AvLay.Child(parent, "LayerGrid");
                items = new TileItem[this.capacity];
                for (int i = 0; i < this.capacity; i++)
                {
                    int idx = i;
                    RectTransform r = AvLay.Child(Rect, "Tile " + i);
                    AvFrame f = AvFrame.Add(r, "Frame", default);
                    f.Radius = 4f; f.Stroke = 1f; f.Bracket = 3.5f;
                    AvLay.Fill(f.rectTransform);

                    AvIcon glyph = glyphFn != null ? glyphFn(i) : AvIcon.Circle;
                    TMP_Text icon = AvIcons.Make(r, glyph, 15f, Color.white);
                    TMP_Text label = AvText.Make(r, "Label", AvTextRole.ProseSmall, "", TextAlignmentOptions.MidlineLeft);
                    AvText.Fit(label, false);

                    var gaugeGo = new GameObject("Seg", typeof(RectTransform), typeof(CanvasRenderer));
                    gaugeGo.transform.SetParent(r, false);
                    var seg = gaugeGo.AddComponent<AvGaugeGraphic>();
                    seg.Shape = AvGaugeShape.Segments;
                    seg.Segments = 4;
                    seg.SegmentGap = 2f;
                    seg.raycastTarget = false;

                    var item = new TileItem { Root = r, Frame = f, Icon = icon, Label = label, SegBar = seg };
                    AvHit hit = AvHit.On(f);
                    hit.Hover = h => { item.Hovered = h; PaintItem(item); };
                    hit.Click = e =>
                    {
                        if (e.button == UnityEngine.EventSystems.PointerEventData.InputButton.Left && item.Enabled)
                            clickFn?.Invoke(idx);
                    };
                    item.Hit = hit;
                    items[i] = item;
                }
                Restyle();
            }

            public void SetData(int newCount, Func<int, string> labels, Func<int, bool> isSelected,
                Action<int> onClick, Func<int, bool> isEnabled = null, Func<int, string> details = null)
            {
                count = Mathf.Clamp(newCount, 0, capacity);
                labelFn = labels;
                selectedFn = isSelected;
                clickFn = onClick;
                enabledFn = isEnabled;
                detailFn = details;
                for (int i = 0; i < capacity; i++)
                {
                    TileItem item = items[i];
                    bool active = i < count;
                    AvLay.Show(item.Root, active);
                    if (!active) continue;
                    string text = labelFn != null ? labelFn(i) : "";
                    bool lit = selectedFn != null && selectedFn(i);
                    bool enabled = enabledFn == null || enabledFn(i);
                    string help = detailFn != null ? detailFn(i) : text;
                    AvText.Set(item.Label, text);
                    item.Lit = lit;
                    item.Enabled = enabled;
                    item.Hit.Interactable = enabled;
                    if (!string.Equals(item.Help, help, StringComparison.Ordinal))
                    {
                        item.Help = help;
                        AvHelpTip.Attach(item.Frame.gameObject, help, item.Label);
                    }
                    PaintItem(item);
                }
            }

            public override float Measure(float width)
            {
                int rows = Mathf.Max(1, Mathf.CeilToInt(capacity / (float)columns));
                return rows * TileH + (rows - 1) * Gap;
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float w = AvFlowMath.ColumnWidth(s.W, columns, Gap);
                for (int i = 0; i < count; i++)
                {
                    float x = (i % columns) * (w + Gap), y = (i / columns) * (TileH + Gap);
                    TileItem item = items[i];
                    AvLay.Place(item.Root, x, y, w, TileH);
                    AvLay.Place(item.Icon.rectTransform, 8f, 9f, 14f, 14f);
                    AvLay.Place(item.Label.rectTransform, 25f, 6f, Mathf.Max(16f, w - 31f), 20f);
                    AvLay.Place((RectTransform)item.SegBar.transform, 8f, TileH - 9f, Mathf.Max(16f, w - 16f), 3f);
                }
            }

            private static void PaintItem(TileItem item)
            {
                Color select = GlassKit.Select();
                Color hair = GlassKit.Hairline();
                Color fill = item.Lit
                    ? GlassKit.Raised()
                    : item.Hovered && item.Enabled ? GlassKit.Raised() : GlassKit.Card();
                Color border = item.Lit
                    ? select.WithAlpha(0.70f)
                    : item.Hovered && item.Enabled ? GlassKit.Frame() : hair.WithAlpha(0.45f);
                if (!item.Enabled) fill = fill.WithAlpha(0.55f);
                item.Frame.Paint(fill, border);
                item.Frame.SetLeftBar(item.Lit ? 2.5f : 0f, item.Enabled ? select : select.WithAlpha(0.50f));
                item.Frame.SetBracket(item.Lit ? 3.5f : 2.5f, item.Lit ? select.WithAlpha(0.75f) : hair.WithAlpha(0.45f));

                Color baseBack = AvStyleHost.FuiColor("surface-inert", AvTheme.SurfaceInert);
                Rgba effBack = Color.Lerp(baseBack, fill, fill.a).ToRgba();
                Color rawInk = item.Lit ? AvStyleHost.FuiInk("ink", AvInk.Ink) : AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                Color rawIcon = item.Lit ? select : AvInk.Dim;
                Color ink = AvTheme.Unity(AvThemes.Lift(rawInk.ToRgba(), effBack));
                Color ic = AvTheme.Unity(AvThemes.Lift(rawIcon.ToRgba(), effBack));
                if (!item.Enabled) { ink = ink.WithAlpha(0.50f); ic = ic.WithAlpha(0.50f); }
                item.Label.color = ink;
                item.Icon.color = ic;

                item.SegBar.Value = item.Lit ? 1f : 0f;
                item.SegBar.Track = hair.WithAlpha(0.55f);
                item.SegBar.FillColor = item.SegBar.FillEnd = item.Enabled ? select : select.WithAlpha(0.45f);
                item.SegBar.SetVerticesDirty();
            }

            public override void Restyle()
            {
                for (int i = 0; i < capacity; i++) PaintItem(items[i]);
            }
        }

        private sealed class LegendCard : AvPart
        {
            private const float Pitch = 24f, BlockW = 10f, BlockH = 12f, Inset = 12f;
            private readonly AvFrame frame;
            private readonly Image[] left = new Image[LegendLabels.Length], right = new Image[LegendLabels.Length];
            private readonly TMP_Text[] labels = new TMP_Text[LegendLabels.Length];

            public LegendCard(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "Legend");
                frame = AvFrame.Add(Rect, "Frame", default);
                frame.Radius = 4f; frame.Stroke = 0f; frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);
                for (int i = 0; i < LegendLabels.Length; i++)
                {
                    left[i] = AvLay.Solid(Rect, "Swatch " + i + "a", Color.white);
                    right[i] = AvLay.Solid(Rect, "Swatch " + i + "b", Color.white);
                    labels[i] = AvText.Make(Rect, "Label " + i, AvTextRole.DataSmall, LegendLabels[i]);
                    AvText.Fit(labels[i], false);
                }
                Restyle();
            }

            private void Paint()
            {
                Color32 friendly = TacticalSectorGrid.FriendlyTint;
                Color32 hostile = TacticalSectorGrid.HostileTint;
                Color32 contestedLeft = new Color32(friendly.r, friendly.g, friendly.b, 150);
                Color32 contestedRight = new Color32(hostile.r, hostile.g, hostile.b, 150);
                Color32 front = FrontlineGraphic.Ink;
                for (int i = 0; i < LegendLabels.Length; i++)
                {
                    Color32 l = i == 1 ? hostile : i == 2 ? contestedLeft : i == 3 ? front
                        : i == 4 || i == 5 ? (Color32)AvTheme.RailInfo : friendly;
                    Color32 r = i == 2 ? contestedRight : i == 4 ? (Color32)AvTheme.RailDanger : l;
                    left[i].color = l;
                    right[i].color = r;
                }
            }

            public override float Measure(float width) =>
                Mathf.CeilToInt(LegendLabels.Length / 2f) * Pitch + Inset * 2f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float half = s.W / 2f;
                for (int i = 0; i < LegendLabels.Length; i++)
                {
                    float colX = Inset + (i % 2) * half, rowY = Inset + (i / 2) * Pitch;
                    AvLay.Place(left[i].rectTransform, colX, rowY, BlockW, BlockH);
                    AvLay.Place(right[i].rectTransform, colX + BlockW, rowY, BlockW, BlockH);
                    AvLay.Place(labels[i], colX + BlockW * 2f + 8f, rowY - 2f, half - BlockW * 2f - Inset - 8f, 16f);
                }
            }

            public override void Restyle()
            {
                Paint();
                frame.Stroke = 1f;
                frame.SetBracket(3.5f, GlassKit.Hairline().WithAlpha(0.55f));
                frame.Paint(GlassKit.Card(), GlassKit.Hairline().WithAlpha(0.45f));
                Color ink = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                foreach (TMP_Text t in labels) t.color = ink;
            }
        }

        protected override void RefreshContent()
        {
            bool available = cachedAvailable = Available;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            cursorPart?.Sync(map);

            ComMapOverlay source = Overlay;
            LogisticsMapOverlay logisticsSource = Logistics;
            bool overlaysReady = available && source != null && source.LayersAvailable;
            bool logisticsReady = available && logisticsSource != null && logisticsSource.Available &&
                (logisticsSource.IndustryVisible || logisticsSource.SupplyVisible);

            if (selectedPage == LayersPage)
            {
                visibleLayers = 0;
                for (int i = 0; i < NativeLayerCount; i++)
                    if (available && NativeLayer(i)) visibleLayers++;
                for (int i = 0; i < OverlayLayerCount; i++)
                    if (OverlayReady(i) && OverlayLayer(i)) visibleLayers++;

                layers.SetData(NativeLayerCount, layerLabelFn, layerSelectedFn, layerClickFn, availableFn, details: layerDetailFn);
                overlays.SetData(OverlayLayerCount, overlayLabelFn, overlaySelectedFn, overlayClickFn, overlayReadyFn, details: overlayDetailFn);
                hover.SetData(HoverSpecs.Length, hoverLabelFn, hoverSelectedFn, hoverClickFn, availableFn, details: hoverDetailFn);
                sizes.SetData(SizeSpecs.Length, sizeLabelFn, sizeSelectedFn, sizeClickFn, availableFn, details: sizeDetailFn);

                bool anyLayer = available && visibleLayers > 0;
                bool everyLayer = available && visibleLayers == ShownLayerTarget();
                presetAll.Interactable = available && !everyLayer;
                presetNone.Interactable = anyLayer;
                presetAll.Help = !available ? "Map is not available yet." : everyLayer
                    ? "Every layer is already shown." : "Show every game layer and every Boscali overlay.";
                presetNone.Help = !available ? "Map is not available yet." : !anyLayer
                    ? "Every layer is already hidden." : "Hide every map layer. Panels and symbols stay as they are.";
                presetDefaults.Help = available
                    ? "Restore the game's defaults: every layer on, unit tooltips and full-size symbols."
                    : "Map is not available yet.";

                bool plotActive = CommsState.PlotScreen.Available && CommsState.PlotScreen.On;
                plotInk.Interactable = plotActive;
                plotInk.Latched = plotActive && CommsState.PlotScreen.ShowOnMap;
            }

            metrics[0].Set(overlaysReady ? AvNum.Fixed(source.CellMetres, 0) + " m" : "—", "",
                overlaysReady ? 1f : 0f, overlaysReady ? AvState.Ready : AvState.Inert);
            metrics[1].Set(overlaysReady ? (source.HasControlData ? "Live" : "No data") : "—", "",
                overlaysReady ? 1f : 0f,
                !overlaysReady ? AvState.Inert : source.HasControlData ? AvState.Ready : AvState.Caution);
            metrics[2].Set(logisticsReady ? AvNum.Fixed(logisticsSource.SiteCount, 0) : "—",
                logisticsReady ? AvNum.Fixed(logisticsSource.RouteCount, 0) + " to front" : "",
                logisticsReady ? 1f : 0f, logisticsReady ? AvState.Ready : AvState.Inert);
            metrics[3].Set(logisticsReady ? AvNum.Fixed(logisticsSource.TruckCount, 0) : "—",
                logisticsReady ? "trucks" : "", logisticsReady ? 1f : 0f, logisticsReady ? AvState.Ready : AvState.Inert);

            if (selectedPage == ToolsPage) RefreshTools();
        }

        private int ShownLayerTarget()
        {
            int total = NativeLayerCount;
            for (int i = 0; i < OverlayLayerCount; i++)
                if (OverlayReady(i)) total++;
            return total;
        }

        private bool ToggleReady() => options != null && SceneSingleton<DynamicMap>.i != null;

        protected override string AmbientStatus() => !Available
            ? "Waiting for map"
            : selectedPage == ToolsPage
                ? MfdMapInteractions.Feedback ?? "Arm a tool here, then right-click the map"
                : AvNum.Fixed(visibleLayers, 0) + "/" + AvNum.Fixed(ShownLayerTarget(), 0) + " layers";
    }
}
