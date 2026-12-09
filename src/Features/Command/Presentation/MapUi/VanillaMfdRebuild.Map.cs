using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Features.Command.Domain;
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
            ("OBJECTIVES", "Mission markers", AvIcon.Flag),
            ("TARGET DETAILS", "Target markers", AvIcon.Target),
            ("JAMMING", "Jam indicators", AvIcon.WaveSine),
            ("GRID LABELS", "Grid coordinates", AvIcon.Ruler2),
            ("PILOTS", "Pilot icons", AvIcon.User),
            ("AIRBASES", "Base icons", AvIcon.Plane),
        };

        private static readonly (string Name, string Sub, AvIcon Glyph)[] OverlaySpecs =
        {
            ("CONTROL FIELD", "Sector control", AvIcon.Shield),
            ("FRONT LINE", "Control boundary", AvIcon.Line),
            ("INDUSTRY", "Factories, depots, ammo dumps", AvIcon.BuildingFactory),
            ("SUPPLY ROUTES", "Depot lines and trucks", AvIcon.Truck),
            ("ROADS", "Road network on the relief", AvIcon.Map2),
        };

        private static readonly (string Name, string Note, MapOptions.TooltipType Mode, AvIcon Glyph)[] HoverSpecs =
        {
            ("OFF", "No hover tooltip", MapOptions.TooltipType.None, AvIcon.X),
            ("UNIT INFO", "Unit information", MapOptions.TooltipType.Info, AvIcon.InfoCircle),
            ("AMMUNITION", "Weapon and ammunition", MapOptions.TooltipType.Ammo, AvIcon.Bolt),
            ("ORDERS", "Current unit orders", MapOptions.TooltipType.Order, AvIcon.ListDetails),
        };

        private static readonly (string Name, string Sub, AvIcon Glyph)[] SizeSpecs =
        {
            ("SMALL", "COMPACT", AvIcon.Minimize),
            ("MEDIUM", "BALANCED", AvIcon.Circle),
            ("LARGE", "FULL SIZE", AvIcon.Maximize),
        };

        private static readonly (string Label, string Help)[] MetricSpecs =
        {
            ("SECTOR CELL", "Sector cell: the side of one control-field cell in metres. Cells only coarsen on very large theaters."),
            ("CONTROL DATA", "Control data: LIVE when ground presence feeds the sector control field, NO DATA before either side has ground units."),
            ("INDUSTRY", "Industry: factories, depots and ammo dumps your side knows of, both sides, and how many friendly ones have a line to the front."),
            ("CONVOYS", "Convoys: supply trucks your side knows of, both sides."),
        };

        private static readonly string[] LegendLabels =
            { "FRIENDLY GROUND", "HOSTILE GROUND", "CONTESTED", "FRONT LINE", "INDUSTRY SITE", "SUPPLY ROUTE" };

        private static readonly string[] RuleNames =
            { "ARMED TOOL", "MOVE WING", "WAYPOINT", "A CARD ON THE SPOT" };

        private readonly MapOptions options;
        private AvSection selectSection, markSection;
        private AvControl[] markTools, viewTools;
        private AvPart[] plotParts;
        private AvNote plotOff, ruleNote;
        private int lastRule = -1, selectedPage, visibleLayers;
        private string lastMarkCaption = "", lastSelCaption = "";

        private MfdPagingGrid layers, overlays, hover, sizes;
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
            (AvIcon.Ruler2, "TOOLS"),
            (AvIcon.LayersSubtract, "LAYERS"),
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
            metrics = MakeMetrics(Console, MetricSpecs);
            BuildTools(CreatePage());
            BuildLayers(CreatePage());
            Console.Orders(ToolsPage, "Arm a MARK or PLOT tool here, then right-click the map. ESC puts it down.");
            Console.Orders(LayersPage, "Left-click a tile to show or hide that layer. ALL ON and HIDE ALL act on every layer.");
        }

        protected override void OnPageChanged(int index)
        {
            selectedPage = index;
            RequestRefresh();
        }

        private void BuildTools(AvFlow page)
        {
            AvCard markCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "MARK & PLOT"));
            AvFlow markFlow = markCard.Flow;
            markSection = markFlow.Section(AvIcon.Ruler2, "MARK", "ARM ONE · RMB PLACES IT · ONLY YOU SEE IT");
            markTools = MakeButtons(markFlow,
                new ButtonSpec("RANGE", () => ArmMark(MfdMapInteractions.MarkTool.Range), AvButtonStyle.Toggle, AvIcon.Ruler2,
                    "Range: right-click the map to drop your range mark."),
                new ButtonSpec("LANDING ZONE", () => ArmMark(MfdMapInteractions.MarkTool.Zone), AvButtonStyle.Toggle, AvIcon.Parachute,
                    "Landing zone: right-click the map; every HALO stick and glider you release aims there."),
                new ButtonSpec("COPY FIX", () => ArmMark(MfdMapInteractions.MarkTool.Fix), AvButtonStyle.Toggle, AvIcon.Copy,
                    "Copy fix: right-click the map to copy that ground's X and Z to the clipboard."),
                new ButtonSpec("CLEAR", () => { MfdMapInteractions.ClearMarks(); RequestRefresh(); }, AvButtonStyle.Default, AvIcon.Eraser,
                    "Clear: remove your range mark and your landing zone."));

            plotOff = markFlow.Add(new AvNote(markFlow.Content, "PLOT off: COMMS is switched off in F1."));
            if (CommsState.PlotScreen.Available) plotParts = CommsState.PlotScreen.Build(markFlow);

            AvCard viewCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "RELIEF CAMERA"));
            AvFlow viewFlow = viewCard.Flow;
            viewFlow.Section(AvIcon.Focus2, "VIEW", "THE RELIEF CAMERA");
            viewTools = MakeButtons(viewFlow,
                new ButtonSpec("NORTH UP", ReliefNavigator.North, AvButtonStyle.Default, AvIcon.CurrentLocation,
                    "North up (click again while North-Up to return to straight top-down view)."),
                new ButtonSpec("TOP / 3D", ReliefNavigator.TogglePerspective, AvButtonStyle.Toggle, AvIcon.Eye,
                    "Switch between straight top-down chart view and tilted 3D relief."),
                new ButtonSpec("FIT MAP", ReliefNavigator.Fit, AvButtonStyle.Default, AvIcon.Maximize,
                    "Fit the whole mission map (Home key). Double-click empty ground to zoom in there."),
                new ButtonSpec("FOLLOW", ReliefNavigator.ToggleFollow, AvButtonStyle.Toggle, AvIcon.Plane,
                    "Follow your aircraft, or drag the map to move freely."),
                new ButtonSpec("WASD", ReliefNavigator.ToggleFly, AvButtonStyle.Toggle, AvIcon.AdjustmentsHorizontal,
                    "Keyboard camera flight: W/A/S/D pan, Q/E turn, R/F tilt while the map is open."));

            AvCard selectCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "SELECTION & INPUT"));
            AvFlow selectFlow = selectCard.Flow;
            selectSection = selectFlow.Section(AvIcon.Target, "SELECT", "LEFT MOUSE · SHIFT BOXES IN · CTRL BOXES OUT");
            MakeButtons(selectFlow,
                new ButtonSpec("FRAME", MfdMapInteractions.FrameSelection, AvButtonStyle.Default, AvIcon.Focus2,
                    "Frame: centre the map on what is selected."),
                new ButtonSpec("SAME TYPE", MfdMapInteractions.SelectSameType, AvButtonStyle.Default, AvIcon.Filter,
                    "Same type: select every visible contact of the first selected one's type and side."),
                new ButtonSpec("CLEAR", MfdMapInteractions.ClearSelectionTool, AvButtonStyle.Default, AvIcon.Eraser,
                    "Clear: empty the selection, and with it your target list while flying."));

            ruleNote = selectFlow.Add(new AvNote(selectFlow.Content, ""));
        }

        private void ArmMark(MfdMapInteractions.MarkTool tool)
        {
            MfdMapInteractions.ArmMark(tool);
            RequestRefresh();
        }

        private void RefreshTools()
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            int rule = map != null ? (int)MfdMapInteractions.RightRule(map) : (int)MapRightClick.Card;
            if (rule != lastRule)
            {
                lastRule = rule;
                ruleNote.Set("RIGHT MOUSE NOW: " + RuleNames[Mathf.Clamp(rule, 0, RuleNames.Length - 1)]);
            }

            int sel = map != null && map.selectedIcons != null ? map.selectedIcons.Count : 0;
            string selCaption = sel + " SELECTED";
            if (selCaption != lastSelCaption)
            {
                lastSelCaption = selCaption;
                selectSection.SetCaption(selCaption + " · SHIFT BOXES IN · CTRL BOXES OUT");
            }

            MfdMapInteractions.MarkTool armed = MfdMapInteractions.ArmedMark;
            bool marked = MfdMapInteractions.Mark.HasValue, zoned = MfdMapInteractions.Zoned;
            markTools[0].Latched = armed == MfdMapInteractions.MarkTool.Range;
            markTools[1].Latched = armed == MfdMapInteractions.MarkTool.Zone;
            markTools[2].Latched = armed == MfdMapInteractions.MarkTool.Fix;
            markTools[1].Interactable = MfdMapInteractions.ZoneOffered;
            markTools[3].Interactable = marked || zoned;
            string markCaption = (marked ? "RANGE MARK SET" : "NO RANGE MARK") + " · " + (zoned ? "LZ SET" : "NO LZ");
            if (markCaption != lastMarkCaption)
            {
                lastMarkCaption = markCaption;
                markSection.SetCaption(markCaption + " · ONLY YOU SEE THEM");
            }

            bool plotOn = CommsState.PlotScreen.Available && CommsState.PlotScreen.On;
            plotOff.SetShown(!plotOn);
            for (int i = 0; plotParts != null && i < plotParts.Length; i++) plotParts[i]?.SetShown(plotOn);
            if (plotOn) CommsState.PlotScreen.Refresh();

            bool relief = MfdTerrainRelief.IsDrawing;
            foreach (AvControl c in viewTools) c.Interactable = relief;
            viewTools[1].Latched = relief && !ReliefNavigator.IsTopDown;
            viewTools[3].Latched = ReliefNavigator.Following;
            viewTools[4].Latched = ReliefNavigator.Flying;
        }

        private void BuildLayers(AvFlow page)
        {
            AvCard gameLayersCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "STOCK LAYERS"));
            AvFlow gameFlow = gameLayersCard.Flow;
            gameFlow.Section(AvIcon.Filter, "GAME LAYERS", "STOCK MAP OPTIONS");
            layers = AddGrid(gameFlow, 3, 2, pager: false, rowHeight: 56f, tile: true,
                glyphs: i => LayerSpecs[Mathf.Clamp(i, 0, LayerSpecs.Length - 1)].Glyph);

            AvCard theaterLayersCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "THEATER LAYERS"));
            AvFlow theaterFlow = theaterLayersCard.Flow;
            theaterFlow.Section(AvIcon.Scale, "THEATER OVERLAYS", "BOSCALI PLOT");
            overlays = AddGrid(theaterFlow, 3, 2, pager: false, rowHeight: 56f, tile: true,
                glyphs: i => OverlaySpecs[Mathf.Clamp(i, 0, OverlaySpecs.Length - 1)].Glyph);

            AvControl[] presetRow = MakeButtons(theaterFlow,
                new ButtonSpec("ALL ON", () => SetAllLayers(true), AvButtonStyle.Default, AvIcon.LayersSubtract),
                new ButtonSpec("HIDE ALL", () => SetAllLayers(false), AvButtonStyle.Default, AvIcon.X),
                new ButtonSpec("DEFAULTS", ApplyDefaults, AvButtonStyle.Default, AvIcon.Refresh),
                new ButtonSpec("PLOT INK", () =>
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

            AvCard displayCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "READOUT & SCALE"));
            AvFlow displayFlow = displayCard.Flow;
            displayFlow.Section(AvIcon.Eye, "DISPLAY", "HOVER READOUT · SYMBOL SCALE");
            hover = AddGrid(displayFlow, 4, 1, pager: false, rowHeight: 56f, tile: true,
                glyphs: i => HoverSpecs[Mathf.Clamp(i, 0, HoverSpecs.Length - 1)].Glyph);
            sizes = AddGrid(displayFlow, 3, 1, pager: false, rowHeight: 56f, tile: true,
                glyphs: i => SizeSpecs[Mathf.Clamp(i, 0, SizeSpecs.Length - 1)].Glyph);

            AvCard legendCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "SYMBOLOGY & LEGEND"));
            AvFlow legendFlow = legendCard.Flow;
            legendFlow.Section(AvIcon.Map2, "MAP KEY", "SIDES · TYPES");
            legendFlow.Add(new LegendCard(legendFlow.Content));
            legendFlow.Add(new SymbolKey(legendFlow.Content));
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

        private sealed class SymbolKey : AvPart
        {
            private const int Columns = 6;
            private const float Pitch = 62f, Inset = 8f, Size = 32f;
            private static readonly (string Label, MapSide Side, MapGlyph Glyph)[] Entries =
            {
                ("FRIENDLY", MapSide.Friendly, MapGlyph.Armor), ("HOSTILE", MapSide.Hostile, MapGlyph.Armor),
                ("UNKNOWN", MapSide.Neutral, MapGlyph.Armor), ("AIRCRAFT", MapSide.Friendly, MapGlyph.Aircraft),
                ("ARMOUR", MapSide.Friendly, MapGlyph.Armor), ("LIGHT", MapSide.Friendly, MapGlyph.Light),
                ("SUPPLY", MapSide.Friendly, MapGlyph.Supply), ("ARTILLERY", MapSide.Friendly, MapGlyph.Artillery),
                ("ANTI-AIR", MapSide.Friendly, MapGlyph.AntiAir), ("SAM", MapSide.Friendly, MapGlyph.Sam),
                ("RADAR", MapSide.Friendly, MapGlyph.Radar), ("SHIP", MapSide.Friendly, MapGlyph.Hull),
            };
            private readonly AvFrame frame;
            private readonly Image[] plates = new Image[Entries.Length];
            private readonly Image[] marks = new Image[Entries.Length];
            private readonly TMP_Text[] labels = new TMP_Text[Entries.Length];

            public SymbolKey(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "Symbol Key");
                frame = AvLay.Framed(Rect, "Frame", AvChamfer.Diagonal(6f), AvTheme.SurfaceInert, AvTheme.Hairline);
                AvLay.Fill(frame.rectTransform);
                for (int i = 0; i < Entries.Length; i++)
                {
                    plates[i] = NewSymbolImage(Rect, "Plate", null, Color.clear);
                    marks[i] = NewSymbolImage(Rect, "Glyph", MapSymbolAtlas.Glyph(Entries[i].Glyph), SideTint(Entries[i].Side));
                    labels[i] = AvText.Make(Rect, "Label " + i, AvTextRole.Micro, Entries[i].Label, TextAlignmentOptions.Center);
                    labels[i].characterSpacing = 1f;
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
                frame.Paint(AvStyleHost.FuiFill("card", AvTheme.SurfaceInert),
                            AvStyleHost.FuiBorder("card", AvTheme.Hairline));
                Color ink = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
                for (int i = 0; i < Entries.Length; i++)
                {
                    labels[i].color = ink;
                    plates[i].color = marks[i].color = SideTint(Entries[i].Side);
                }
            }
        }

        private sealed class LegendCard : AvPart
        {
            private const float Pitch = 24f, BlockW = 10f, BlockH = 12f, Inset = 10f;
            private readonly AvFrame frame;
            private readonly Image[] left = new Image[LegendLabels.Length], right = new Image[LegendLabels.Length];
            private readonly TMP_Text[] labels = new TMP_Text[LegendLabels.Length];

            public LegendCard(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "Legend");
                frame = AvLay.Framed(Rect, "Frame", AvChamfer.Diagonal(6f), AvTheme.SurfaceInert, AvTheme.Hairline);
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
                frame.Paint(AvStyleHost.FuiFill("card", AvTheme.SurfaceInert),
                            AvStyleHost.FuiBorder("card", AvTheme.Hairline));
                Color ink = AvStyleHost.FuiInk("row-sub", AvTheme.Dim);
                foreach (TMP_Text t in labels) t.color = ink;
            }
        }

        protected override void RefreshContent()
        {
            bool available = cachedAvailable = Available;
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

            metrics[0].Set(overlaysReady ? AvNum.Fixed(source.CellMetres, 0) : "—", "M",
                overlaysReady ? 1f : 0f, overlaysReady ? AvState.Ready : AvState.Inert);
            metrics[1].Set(overlaysReady ? (source.HasControlData ? "LIVE" : "NO DATA") : "—", "",
                overlaysReady ? 1f : 0f,
                !overlaysReady ? AvState.Inert : source.HasControlData ? AvState.Ready : AvState.Caution);
            metrics[2].Set(logisticsReady ? AvNum.Fixed(logisticsSource.SiteCount, 0) : "—",
                logisticsReady ? AvNum.Fixed(logisticsSource.RouteCount, 0) + " TO FRONT" : "",
                logisticsReady ? 1f : 0f, logisticsReady ? AvState.Ready : AvState.Inert);
            metrics[3].Set(logisticsReady ? AvNum.Fixed(logisticsSource.TruckCount, 0) : "—",
                logisticsReady ? "TRUCKS" : "", logisticsReady ? 1f : 0f, logisticsReady ? AvState.Ready : AvState.Inert);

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
            ? "WAITING FOR MAP"
            : selectedPage == ToolsPage
                ? MfdMapInteractions.Feedback ?? "ARM A TOOL HERE, THEN RIGHT-CLICK THE MAP"
                : AvNum.Fixed(visibleLayers, 0) + "/" + AvNum.Fixed(ShownLayerTarget(), 0) + " LAYERS";
    }
}
