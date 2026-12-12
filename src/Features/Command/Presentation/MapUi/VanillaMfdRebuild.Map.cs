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
    private sealed partial class MapPresenter : Presenter
    {
        private const int NativeLayerCount = 6, OverlayLayerCount = 5, RoadsLayer = 4, ToolsPage = 0, LayersPage = 1;

        private static readonly (string Name, AvIcon Glyph)[] LayerSpecs =
        {
            (MfdStrings.Map.Objectives, AvIcon.Flag),
            (MfdStrings.Map.TargetDetails, AvIcon.Target),
            (MfdStrings.Map.Jamming, AvIcon.WaveSine),
            (MfdStrings.Map.GridLabels, AvIcon.Ruler2),
            (MfdStrings.Map.Pilots, AvIcon.User),
            (MfdStrings.Map.Airbases, AvIcon.Plane),
        };

        private static readonly (string Name, AvIcon Glyph)[] OverlaySpecs =
        {
            (MfdStrings.Map.ControlField, AvIcon.Shield),
            (MfdStrings.Map.FrontLine, AvIcon.Line),
            (MfdStrings.Map.Industry, AvIcon.BuildingFactory),
            (MfdStrings.Map.SupplyRoutes, AvIcon.Truck),
            (MfdStrings.Map.Roads, AvIcon.Map2),
        };

        private static readonly (string Name, MapOptions.TooltipType Mode, AvIcon Glyph)[] HoverSpecs =
        {
            (MfdStrings.Map.Off, MapOptions.TooltipType.None, AvIcon.X),
            (MfdStrings.Map.UnitInfo, MapOptions.TooltipType.Info, AvIcon.InfoCircle),
            (MfdStrings.Map.Ammunition, MapOptions.TooltipType.Ammo, AvIcon.Bolt),
            (MfdStrings.Map.Orders, MapOptions.TooltipType.Order, AvIcon.ListDetails),
        };

        private static readonly (string Name, AvIcon Glyph)[] SizeSpecs =
        {
            (MfdStrings.Map.Small, AvIcon.Minimize),
            (MfdStrings.Map.Medium, AvIcon.Circle),
            (MfdStrings.Map.Large, AvIcon.Maximize),
        };

        private static readonly string[] LegendLabels =
            { MfdStrings.Map.FriendlyGround, MfdStrings.Map.HostileGround, MfdStrings.Map.Contested, MfdStrings.Map.FrontLine, MfdStrings.Map.IndustrySite, MfdStrings.Map.SupplyRoute };

        private static readonly string[] RuleNames =
            { MfdStrings.Map.ArmedTool, MfdStrings.Map.MoveWing, MfdStrings.Map.Waypoint, MfdStrings.Map.ACardOnTheSpot };

        private readonly MapOptions options;
        private AvSection viewSection, selectSection, markSection;
        private AvButtons viewBar, selectBar;
        private AvControl[] markTools, viewTools;
        private AvPart[] plotParts;
        private CursorReadoutPart cursorPart;
        private MarkReadoutPart markReadout;
        private AvNote plotOff;
        private int lastRule = -1, selectedPage;
        private string lastMarkCaption = "", lastSelCaption = "";

        private LayerTileGrid layers, overlays, hover, sizes;
        private AvSection flatSection, lensSection, displaySection;
        private LegendCard flatLegend;
        private SymbolKey symbols;
        private bool? satelliteLayout;
        private AvControl presetAll, presetNone, plotInk;
        private AvStatRow layerStats;
        private bool cachedAvailable;
        private readonly Func<int, string> layerLabelFn, overlayLabelFn, hoverLabelFn, sizeLabelFn;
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
            overlayLabelFn = i => satelliteLayout == true ? SatelliteConsole.Title((SatelliteMode)i) : OverlaySpecs[i].Name;
            overlaySelectedFn = i => satelliteLayout == true ? SatelliteOverlay.Mode == (SatelliteMode)i : OverlayReady(i) && OverlayLayer(i);
            overlayClickFn = i =>
            {
                if (ToggleReady() && satelliteLayout == MfdTerrainRelief.IsDrawing)
                {
                    if (satelliteLayout == true) SatelliteOverlay.SetMode((SatelliteMode)i);
                    else if (OverlayReady(i)) SetOverlayLayer(i, !OverlayLayer(i));
                }
                RequestRefresh();
            };
            overlayReadyFn = i => cachedAvailable && (satelliteLayout == true || OverlayReady(i));
            hoverLabelFn = i => HoverSpecs[i].Name;
            hoverSelectedFn = i => cachedAvailable && this.options.tooltipType == HoverSpecs[i].Mode;
            hoverClickFn = i => { if (ToggleReady()) this.options.SetToolTipType((int)HoverSpecs[i].Mode); RequestRefresh(); };
            sizeLabelFn = i => SizeSpecs[i].Name + " " + AvNum.Percent((60 + 20 * i) / 100f, 0);
            sizeSelectedFn = i => cachedAvailable && Mathf.Approximately(this.options.iconSize, .6f + .2f * i);
            sizeClickFn = i => { if (ToggleReady()) this.options.SetIconSize(i); RequestRefresh(); };
        }

        protected override (AvIcon Icon, string Label)[] TabItems => new[]
        {
            (AvIcon.Ruler2, "Tools"),
            (AvIcon.LayersSubtract, "Layers"),
            (AvIcon.Runway, "Fields"),
        };

        private bool Available => options != null && SceneSingleton<DynamicMap>.i != null;
        private static ComMapOverlay Overlay => ComMapOverlay.Active;
        private static LogisticsMapOverlay Logistics => LogisticsMapOverlay.Active;
        private static RoadMapOverlay Roads => RoadMapOverlay.Active;

        protected override void BuildContent()
        {
            Console.SetTabTip(0, "Mark locations, draw and manage your selection.");
            Console.SetTabTip(1, "Choose map overlays and symbol sizes.");
            Console.SetTabTip(2, "Find a friendly station and check hangar availability.");
            cursorPart = new CursorReadoutPart(Console.Root);
            Console.HeaderRight(cursorPart, 176f);
            BuildTools(CreatePage());
            BuildLayers(CreatePage());
            BuildFields(CreatePage());
        }

        protected override void OnPageChanged(int index)
        {
            selectedPage = index;
            if (index == FieldsPage) nextFieldRefresh = 0f;
            RequestRefresh();
        }

        private void BuildTools(AvFlow page)
        {
            markSection = page.Section(AvIcon.Designator, MfdStrings.Map.Mark, "");
            var markCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, brackets: false));
            AvFlow mf = markCard.Flow;
            markReadout = mf.Add(new MarkReadoutPart(mf.Content));
            markTools = MakeButtons(mf,
                new AvControl.Spec(MfdStrings.Map.Range, () => ArmMark(MfdMapInteractions.MarkTool.Range), AvButtonStyle.Toggle, AvIcon.Ruler2),
                new AvControl.Spec(MfdStrings.Map.LandingZoneLabel, () => ArmMark(MfdMapInteractions.MarkTool.Zone), AvButtonStyle.Toggle, AvIcon.Parachute),
                new AvControl.Spec(MfdStrings.Map.CopyFix, () => ArmMark(MfdMapInteractions.MarkTool.Fix), AvButtonStyle.Toggle, AvIcon.Copy),
                new AvControl.Spec(MfdStrings.Map.ClearLabel, () => { MfdMapInteractions.ClearMarks(); RequestRefresh(); }, AvButtonStyle.Quiet, AvIcon.Eraser));

            AvTip.Set(markTools[0].Rect, "Right-click the map to set a reference for distance and bearing.");
            AvTip.Set(markTools[1].Rect, "Right-click the map to place a landing zone.");
            AvTip.Set(markTools[2].Rect, "Right-click the map to copy its coordinates.");
            AvTip.Set(markTools[3].Rect, "Remove the current fix and landing zone.");
            plotOff = page.Add(new AvNote(page.Content, MfdStrings.Map.PlotOffCommsIsSwitchedOffIn));
            if (CommsState.PlotScreen.Available) plotParts = CommsState.PlotScreen.Build(page);

            viewSection = page.Section(AvIcon.Focus2, MfdStrings.Map.View, "");
            viewBar = page.Buttons(
                new AvControl.Spec(MfdStrings.Map.NorthUp, ReliefNavigator.North, AvButtonStyle.Default, AvIcon.CurrentLocation),
                new AvControl.Spec(MfdStrings.Map.Top3d, ReliefNavigator.TogglePerspective, AvButtonStyle.Toggle, AvIcon.Eye),
                new AvControl.Spec(MfdStrings.Map.FitMap, ReliefNavigator.Fit, AvButtonStyle.Default, AvIcon.Maximize),
                new AvControl.Spec(MfdStrings.Map.FollowLabel, ReliefNavigator.ToggleFollow, AvButtonStyle.Toggle, AvIcon.Plane),
                new AvControl.Spec(MfdStrings.Map.Wasd, ReliefNavigator.ToggleFly, AvButtonStyle.Toggle, AvIcon.AdjustmentsHorizontal));
            viewTools = viewBar.Controls;
            AvTip.Set(viewTools[0].Rect, "Rotate the map so north is at the top.");
            AvTip.Set(viewTools[1].Rect, "Switch between the overhead and tilted views.");
            AvTip.Set(viewTools[2].Rect, "Zoom out to show the full map.");
            AvTip.Set(viewTools[3].Rect, "Keep your aircraft centered.");
            AvTip.Set(viewTools[4].Rect, "Use WASD to move the map camera.");

            selectSection = page.Section(AvIcon.Target, MfdStrings.Map.Select, "");
            selectBar = page.Buttons(
                new AvControl.Spec(MfdStrings.Map.FrameLabel, MfdMapInteractions.FrameSelection, AvButtonStyle.Default, AvIcon.Focus2),
                new AvControl.Spec(MfdStrings.Map.SameTypeLabel, MfdMapInteractions.SelectSameType, AvButtonStyle.Default, AvIcon.Filter),
                new AvControl.Spec(MfdStrings.Map.ClearLabel, MfdMapInteractions.ClearSelectionTool, AvButtonStyle.Default, AvIcon.Eraser));

            AvTip.Set(selectBar.Controls[0].Rect, "Fit the selected icons in the map view.");
            AvTip.Set(selectBar.Controls[1].Rect, "Select icons of the same type.");
            AvTip.Set(selectBar.Controls[2].Rect, "Clear the current selection.");
        }

        private void ArmMark(MfdMapInteractions.MarkTool tool)
        {
            MfdMapInteractions.ArmMark(tool);
            RequestRefresh();
        }

        private void RefreshTools()
        {
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            bool cornerChrome = MfdRailPatch.IsApplied && !MfdTerrainRelief.IsDrawing;
            viewSection.SetShown(!cornerChrome);
            viewBar.SetShown(!cornerChrome);
            selectSection.SetShown(!cornerChrome);
            selectBar.SetShown(!cornerChrome);

            if (!cornerChrome)
            {
                int rule = map != null ? (int)MfdMapInteractions.RightRule(map) : (int)MapRightClick.Card;
                if (rule != lastRule)
                {
                    lastRule = rule;
                    AvTip.Set(selectSection.Rect, "Shift adds to a box selection. Ctrl removes from it.\n" +
                        MfdStrings.Map.RightMouseNow(RuleNames[Mathf.Clamp(rule, 0, RuleNames.Length - 1)]));
                }

                int sel = map != null && map.selectedIcons != null ? map.selectedIcons.Count : 0;
                string selCaption = MfdStrings.Map.Selected(sel);
                if (selCaption != lastSelCaption)
                {
                    lastSelCaption = selCaption;
                    selectSection.SetCaption(sel > 0 ? selCaption : "");
                }

                bool relief = MfdTerrainRelief.IsDrawing;
                viewSection.SetCaption(relief ? (ReliefNavigator.IsTopDown ? MfdStrings.Map.TopDownChart : MfdStrings.Map.Tilted3dRelief) : MfdStrings.Map.Value3dReliefOffLabel);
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
            string markCaption = marked && zoned ? MfdStrings.Map.RangeMarkLzSet : marked ? MfdStrings.Map.RangeMarkSet : zoned ? MfdStrings.Map.LzSet : "";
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
            page.Section(AvIcon.Filter, MfdStrings.Map.GameLayers);
            layers = page.Add(new LayerTileGrid(page.Content, 3, NativeLayerCount,
                i => LayerSpecs[Mathf.Clamp(i, 0, LayerSpecs.Length - 1)].Glyph));

            flatSection = page.Section(AvIcon.Scale, MfdStrings.Map.TheaterOverlays);
            lensSection = page.Section(AvIcon.Map2, MfdStrings.Map.MapViews);
            overlays = page.Add(new LayerTileGrid(page.Content, 3, OverlayLayerCount, i => OverlaySpecs[i].Glyph));
            layerStats = AvStatRow.AddTo(page, MfdStrings.Map.Cell, MfdStrings.Map.Control, MfdStrings.Map.Industry, MfdStrings.Map.Convoys);

            AvControl[] presetRow = MakeButtons(page,
                new AvControl.Spec(MfdStrings.Map.AllOn, () => SetAllLayers(true), AvButtonStyle.Default, AvIcon.LayersSubtract),
                new AvControl.Spec(MfdStrings.Map.HideAll, () => SetAllLayers(false), AvButtonStyle.Default, AvIcon.X),
                new AvControl.Spec(MfdStrings.Map.Defaults, ApplyDefaults, AvButtonStyle.Default, AvIcon.Refresh),
                new AvControl.Spec(MfdStrings.Map.PlotInk, () =>
                {
                    if (CommsState.PlotScreen.Available && CommsState.PlotScreen.On)
                        CommsState.PlotScreen.ShowOnMap = !CommsState.PlotScreen.ShowOnMap;
                    RequestRefresh();
                }, AvButtonStyle.Toggle, AvIcon.Pencil));
            presetAll = presetRow[0];
            presetNone = presetRow[1];
            plotInk = presetRow[3];
            AvTip.Set(presetRow[2].Rect, "Restore the default layer and display settings.");
            AvTip.Set(plotInk.Rect, "Show or hide team drawings without erasing them.");

            displaySection = page.Section(AvIcon.Eye, MfdStrings.Map.Display, MfdStrings.Map.HoverReadoutSymbolScale);
            hover = page.Add(new LayerTileGrid(page.Content, 4, HoverSpecs.Length,
                i => HoverSpecs[Mathf.Clamp(i, 0, HoverSpecs.Length - 1)].Glyph));
            sizes = page.Add(new LayerTileGrid(page.Content, 3, SizeSpecs.Length,
                i => SizeSpecs[Mathf.Clamp(i, 0, SizeSpecs.Length - 1)].Glyph));
            AvTip.Set(hover.Rect, "Choose what appears when you hover over a map icon.");
            AvTip.Set(sizes.Rect, "Adjust the size of map symbols.");

            flatLegend = page.Add(new LegendCard(page.Content));
            symbols = page.Add(new SymbolKey(page.Content));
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

        private bool OverlayReady(int index) => index < 2 ? Overlay != null && Overlay.LayersAvailable
            : index < 4 ? Logistics != null && Logistics.Available
            : index == RoadsLayer && Roads != null && Roads.Available;

        private void SetAllLayers(bool visible)
        {
            if (Available)
            {
                for (int i = 0; i < NativeLayerCount; i++)
                    if (NativeLayer(i) != visible) ToggleNativeLayer(i);
                if (MfdTerrainRelief.IsDrawing) SatelliteOverlay.SetTacticalLayers(visible, visible);
                else for (int i = 0; i < OverlayLayerCount; i++)
                    if (OverlayReady(i)) SetOverlayLayer(i, visible);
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
                if (MfdTerrainRelief.IsDrawing) SatelliteOverlay.ResetViews();
                else for (int i = 0; i < OverlayLayerCount; i++)
                    if (OverlayReady(i)) SetOverlayLayer(i, i != RoadsLayer);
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
                caption = AvText.Make(Rect, "Caption", AvTextRole.Micro, MfdStrings.Map.Cursor, TextAlignmentOptions.Right);
                fix = AvText.Make(Rect, "Fix", AvTextRole.DataStrong, "—", TextAlignmentOptions.Right);
                Restyle();
            }

            public void Sync(DynamicMap map)
            {
                GlobalPosition? cursor = MfdMapInteractions.Cursor;
                AvText.Set(fix, cursor.HasValue ? GlassKit.FormatGridFix(map, cursor.Value) : "—");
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
            private readonly TMP_Text[] keys = new TMP_Text[3];
            private readonly TMP_Text[] values = new TMP_Text[3];
            private bool hasFix;

            public MarkReadoutPart(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "MarkReadout");
                string[] labels = { MfdStrings.Map.Fix, MfdStrings.Map.Range, MfdStrings.Map.Bearing };
                for (int i = 0; i < labels.Length; i++)
                {
                    keys[i] = AvText.Make(Rect, "Key " + i, AvTextRole.Micro, labels[i]);
                    values[i] = AvText.Make(Rect, "Value " + i, i == 0 ? AvTextRole.Title : AvTextRole.DataStrong,
                        i == 0 ? MfdStrings.Map.NoFix : "—");
                    AvText.Fit(values[i], false);
                }
                ShowDetail(false);
                Restyle();
            }

            public void Sync(DynamicMap map)
            {
                GlobalPosition? mark = MfdMapInteractions.Mark;
                GlobalPosition? cursor = MfdMapInteractions.Cursor;
                if (hasFix != mark.HasValue)
                {
                    hasFix = mark.HasValue;
                    if (!hasFix) ShowDetail(false);
                    Owner?.RequestRelayout();
                }
                AvText.Set(values[0], mark.HasValue ? GlassKit.FormatGridFix(map, mark.Value) : MfdStrings.Map.NoFix);
                if (!mark.HasValue || !cursor.HasValue)
                {
                    AvText.Set(values[1], "—");
                    AvText.Set(values[2], "—");
                    return;
                }
                float km = MapFix.Range(mark.Value.x, mark.Value.z, cursor.Value.x, cursor.Value.z) / 1000f;
                int bearing = MapFix.Bearing(mark.Value.x, mark.Value.z, cursor.Value.x, cursor.Value.z);
                AvText.Set(values[1], MfdStrings.Map.Km(AvNum.Fixed(km, 1)));
                AvText.Set(values[2], bearing.ToString("000") + "°");
            }

            private void ShowDetail(bool show)
            {
                for (int i = 0; i < keys.Length; i++)
                {
                    AvLay.Show(keys[i], show);
                    if (i > 0) AvLay.Show(values[i], show);
                }
            }

            public override float Measure(float width) => !hasFix ? 30f : width < 300f ? 84f : 48f;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                const float pad = 8f;
                float inner = Mathf.Max(1f, s.W - 2f * pad);
                if (!hasFix)
                {
                    AvLay.Place(values[0], 0f, 0f, s.W, 30f);
                    return;
                }
                bool narrow = s.W < 300f;
                float fixW = narrow ? inner : inner * 0.48f;
                float cell = (narrow ? inner : inner - fixW) * 0.5f;
                for (int i = 0; i < 3; i++)
                {
                    float x = pad + (i == 0 ? 0f : (narrow ? 0f : fixW) + (i - 1) * cell);
                    float y = narrow && i > 0 ? 44f : 4f;
                    float width = Mathf.Max(1f, (i == 0 ? fixW : cell) - pad);
                    AvLay.Place(keys[i], x, y, width, 15f);
                    AvLay.Place(values[i], x, y + 15f, width, 20f);
                }
                ShowDetail(true);
            }

            public override void Restyle()
            {
                for (int i = 0; i < 3; i++)
                {
                    keys[i].color = AvStyleHost.FuiInk("row-sub", AvInk.Dim);
                    values[i].color = AvInk.Ink;
                }
            }
        }

        private sealed class SymbolKey : AvPart
        {
            private static int Columns(float width) => Mathf.Clamp(Mathf.FloorToInt((width - 2f * Inset) / 64f), 1, 6);
            private const float Pitch = 62f, Inset = 12f, Size = 32f;
            private static readonly (string Label, MapSide Side, MapGlyph Glyph)[] Entries =
            {
                (MfdStrings.Map.Friendly, MapSide.Friendly, MapGlyph.Armor), (MfdStrings.Map.HostileLabel, MapSide.Hostile, MapGlyph.Armor),
                (MfdStrings.Map.Unknown, MapSide.Neutral, MapGlyph.Armor), (MfdStrings.Map.Aircraft, MapSide.Friendly, MapGlyph.Aircraft),
                (MfdStrings.Map.Armour, MapSide.Friendly, MapGlyph.Armor), (MfdStrings.Map.Light, MapSide.Friendly, MapGlyph.Light),
                (MfdStrings.Map.Supply, MapSide.Friendly, MapGlyph.Supply), (MfdStrings.Map.Artillery, MapSide.Friendly, MapGlyph.Artillery),
                (MfdStrings.Map.AntiAir, MapSide.Friendly, MapGlyph.AntiAir), (MfdStrings.Map.Sam, MapSide.Friendly, MapGlyph.Sam),
                (MfdStrings.Map.Radar, MapSide.Friendly, MapGlyph.Radar), (MfdStrings.Map.Ship, MapSide.Friendly, MapGlyph.Hull),
            };
            private readonly SatelliteLegendGlyphs satelliteGlyphs;
            private bool satellite;
            private readonly AvFrame frame;
            private readonly Image[] plates = new Image[Entries.Length];
            private readonly Image[] marks = new Image[Entries.Length];
            private readonly TMP_Text[] labels = new TMP_Text[Entries.Length];

            public SymbolKey(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "Symbol Key");
                frame = AvFrame.Add(Rect, "Frame", default);
                frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
                AvLay.Fill(frame.rectTransform);
                satelliteGlyphs = AvLay.Child(Rect, "Chart contact symbols").gameObject.AddComponent<SatelliteLegendGlyphs>();
                satelliteGlyphs.raycastTarget = false;
                satelliteGlyphs.gameObject.SetActive(false);
                for (int i = 0; i < Entries.Length; i++)
                {
                    plates[i] = NewSymbolImage(Rect, "Plate", null, Color.clear);
                    marks[i] = NewSymbolImage(Rect, "Glyph", MapSymbolAtlas.Glyph(Entries[i].Glyph), SideTint(Entries[i].Side));
                    labels[i] = AvText.Make(Rect, "Label " + i, AvTextRole.ProseSmall, Entries[i].Label, TextAlignmentOptions.Center);
                    AvText.Fit(labels[i], false);
                }
                Restyle();
            }

            public void SetSatellite(bool value)
            {
                if (satellite == value) return;
                satellite = value;
                AvBind.Active(satelliteGlyphs, value);
                for (int i = 0; i < Entries.Length; i++)
                {
                    AvBind.Active(plates[i], !value);
                    AvBind.Active(marks[i], !value);
                    AvText.Set(labels[i], value ? SatelliteLegendGlyphs.Items[i].label : Entries[i].Label);
                    labels[i].alignment = value ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center;
                }
                Changed();
            }

            private static int ChartColumns(float width) => Mathf.Clamp(Mathf.FloorToInt((width - 2f * Inset) / 102f), 1, 4);

            public override float Measure(float width) => Inset * 2f + (satellite
                ? Mathf.CeilToInt(SatelliteLegendGlyphs.Items.Length / (float)ChartColumns(width)) * 27f
                : Mathf.CeilToInt(Entries.Length / (float)Columns(width)) * Pitch);

            public override void Place(AvSlot s)
            {
                base.Place(s);
                if (satellite)
                {
                    AvLay.Place(satelliteGlyphs.rectTransform, 0, 0, s.W, s.H);
                    int n = ChartColumns(s.W);
                    float cellWidth = (s.W - Inset * 2f) / n;
                    for (int i = 0; i < labels.Length; i++)
                    {
                        float x = Inset + i % n * cellWidth, y = Inset + i / n * 27f;
                        satelliteGlyphs.Centres[i] = new Vector2(x + 10f, -y - 13.5f);
                        AvLay.Place(labels[i], x + 24f, y, cellWidth - 26f, 27f);
                    }
                    satelliteGlyphs.SetVerticesDirty();
                    return;
                }
                int columns = Columns(s.W);
                float cell = (s.W - Inset * 2f) / columns;
                int rows = Mathf.CeilToInt(Entries.Length / (float)columns);
                float pitch = Mathf.Max(Pitch, (s.H - Inset * 2f) / rows);
                float inner = Size / MapSymbology.PlateRatio;
                for (int i = 0; i < Entries.Length; i++)
                {
                    float x = Inset + (i % columns) * cell, y = Inset + (i / columns) * pitch;
                    Vector2 pos = new Vector2(x + cell * .5f, -(y + Size * .5f));
                    plates[i].rectTransform.anchoredPosition = marks[i].rectTransform.anchoredPosition = pos;
                    plates[i].rectTransform.sizeDelta = new Vector2(Size, Size);
                    marks[i].rectTransform.sizeDelta = new Vector2(inner, inner);
                    AvLay.Place(labels[i], x, y + Size + 4f, cell, 16f);
                }
            }

            public override void Restyle()
            {
                frame.Paint(GlassKit.Sunken(), Color.clear);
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
            private const float TileH = 38f, Gap = 5f;
            private readonly int columns, capacity;
            private readonly TileItem[] items;
            private int count;
            private Func<int, string> labelFn;
            private Func<int, bool> selectedFn, enabledFn;
            private Action<int> clickFn;

            private sealed class TileItem
            {
                public RectTransform Root;
                public AvFrame Frame;
                public TMP_Text Icon, Label;
                public AvHit Hit;
                public bool Lit, Enabled = true, Hovered;
            }

            public LayerTileGrid(RectTransform parent, int columns, int capacity, Func<int, AvIcon> glyphFn)
            {
                this.columns = Mathf.Max(1, columns);
                this.capacity = Mathf.Max(1, capacity);
                count = this.capacity;
                Rect = AvLay.Child(parent, "LayerGrid");
                items = new TileItem[this.capacity];
                for (int i = 0; i < this.capacity; i++)
                {
                    int idx = i;
                    RectTransform r = AvLay.Child(Rect, "Tile " + i);
                    AvFrame f = AvFrame.Add(r, "Frame", default);
                    f.Radius = 2f; f.Stroke = 1f;
                    AvLay.Fill(f.rectTransform);

                    AvIcon glyph = glyphFn != null ? glyphFn(i) : AvIcon.Circle;
                    TMP_Text icon = AvIcons.Make(r, glyph, 16f, Color.white);
                    TMP_Text label = AvText.Make(r, "Label", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
                    AvText.Fit(label, true);

                    var item = new TileItem { Root = r, Frame = f, Icon = icon, Label = label };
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

            public void SetGlyph(int i, AvIcon glyph) => AvIcons.Set(items[i].Icon, glyph, 16f);

            public void SetData(int newCount, Func<int, string> labels, Func<int, bool> isSelected,
                Action<int> onClick, Func<int, bool> isEnabled = null)
            {
                int shown = Mathf.Clamp(newCount, 0, capacity);
                if (shown != count) { count = shown; Changed(); }
                labelFn = labels;
                selectedFn = isSelected;
                clickFn = onClick;
                enabledFn = isEnabled;
                for (int i = 0; i < capacity; i++)
                {
                    TileItem item = items[i];
                    bool active = i < count;
                    AvLay.Show(item.Root, active);
                    if (!active) continue;
                    string text = labelFn != null ? labelFn(i) : "";
                    bool lit = selectedFn != null && selectedFn(i);
                    bool enabled = enabledFn == null || enabledFn(i);
                    AvText.Set(item.Label, text);
                    if (item.Lit == lit && item.Enabled == enabled) continue;
                    item.Lit = lit;
                    item.Enabled = enabled;
                    item.Hit.Interactable = enabled;
                    PaintItem(item);
                }
            }

            private int VisibleColumns(float width) =>
                Mathf.Clamp(Mathf.FloorToInt((width + Gap) / (106f + Gap)), 1, columns);

            public override float Measure(float width)
            {
                int rows = Mathf.Max(1, Mathf.CeilToInt(count / (float)VisibleColumns(width)));
                return rows * TileH + (rows - 1) * Gap;
            }

            public override void Place(AvSlot s)
            {
                base.Place(s);
                int shownColumns = VisibleColumns(s.W);
                float w = AvFlowMath.ColumnWidth(s.W, shownColumns, Gap);
                for (int i = 0; i < capacity; i++)
                {
                    float x = (i % shownColumns) * (w + Gap), y = (i / shownColumns) * (TileH + Gap);
                    TileItem item = items[i];
                    AvLay.Place(item.Root, x, y, w, TileH);
                    AvLay.Place(item.Icon.rectTransform, 8f, (TileH - 16f) * 0.5f, 16f, 16f);
                    AvLay.Place(item.Label.rectTransform, 30f, 0f, Mathf.Max(1f, w - 36f), TileH);
                }
            }

            private static void PaintItem(TileItem item) =>
                GlassKit.Toggle(item.Frame, item.Label, item.Icon, item.Lit, item.Hovered, item.Enabled);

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
                frame.Radius = 0f; frame.Stroke = 0f; frame.Bracket = 0f;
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
            if (selectedPage == ToolsPage) { RefreshTools(); return; }
            if (selectedPage == FieldsPage) { RefreshFields(map); return; }

            if (selectedPage != LayersPage) return;
            bool satellite = MfdTerrainRelief.IsDrawing;
            if (satelliteLayout != satellite)
            {
                satelliteLayout = satellite;
                flatSection.SetShown(!satellite);
                lensSection.SetShown(satellite);
                flatLegend.SetShown(!satellite);
                symbols.SetSatellite(satellite);
                layerStats.SetShown(!satellite);
                hover.SetShown(!satellite);
                displaySection.SetCaption(satellite ? MfdStrings.Map.SymbolScale : MfdStrings.Map.HoverReadoutSymbolScale);
                for (int i = 0; i < (satellite ? SatelliteConsole.ModeCount : OverlayLayerCount); i++)
                    overlays.SetGlyph(i, satellite ? SatelliteConsole.Icon((SatelliteMode)i) : OverlaySpecs[i].Glyph);
            }
            int visible = 0, enabled = NativeLayerCount;
            for (int i = 0; i < NativeLayerCount; i++)
                if (available && NativeLayer(i)) visible++;
            if (satellite)
            {
                enabled += 2;
                if (SatelliteOverlay.RoadsOn) visible++;
                if (SatelliteOverlay.SensorsOn) visible++;
            }
            else
            {
                for (int i = 0; i < OverlayLayerCount; i++)
                    if (OverlayReady(i))
                    {
                        enabled++;
                        if (OverlayLayer(i)) visible++;
                    }
            }
            layers.SetData(NativeLayerCount, layerLabelFn, layerSelectedFn, layerClickFn, availableFn);
            overlays.SetData(satellite ? SatelliteConsole.ModeCount : OverlayLayerCount, overlayLabelFn, overlaySelectedFn, overlayClickFn, overlayReadyFn);
            if (!satellite) hover.SetData(HoverSpecs.Length, hoverLabelFn, hoverSelectedFn, hoverClickFn, availableFn);
            sizes.SetData(SizeSpecs.Length, sizeLabelFn, sizeSelectedFn, sizeClickFn, availableFn);
            presetAll.Interactable = available && visible < enabled;
            presetNone.Interactable = available && visible > 0;

            bool plotActive = CommsState.PlotScreen.Available && CommsState.PlotScreen.On;
            plotInk.Interactable = plotActive;
            plotInk.Latched = plotActive && CommsState.PlotScreen.ShowOnMap;
            if (satellite) return;

            ComMapOverlay source = Overlay;
            LogisticsMapOverlay logisticsSource = Logistics;
            bool overlaysReady = available && source != null && source.LayersAvailable;
            bool logisticsReady = available && logisticsSource != null && logisticsSource.Available &&
                (logisticsSource.IndustryVisible || logisticsSource.SupplyVisible);
            layerStats.Set(0, overlaysReady ? MfdStrings.Map.M(AvNum.Fixed(source.CellMetres, 0)) : "—", "",
                overlaysReady ? AvState.Ready : AvState.Inert);
            layerStats.Set(1, overlaysReady ? (source.HasControlData ? MfdStrings.Map.Live : MfdStrings.Map.NoData) : "—", "",
                !overlaysReady ? AvState.Inert : source.HasControlData ? AvState.Ready : AvState.Caution);
            layerStats.Set(2, logisticsReady ? AvNum.Fixed(logisticsSource.SiteCount, 0) : "—",
                logisticsReady ? MfdStrings.Map.ToFront(AvNum.Fixed(logisticsSource.RouteCount, 0)) : "",
                logisticsReady ? AvState.Ready : AvState.Inert);
            layerStats.Set(3, logisticsReady ? AvNum.Fixed(logisticsSource.TruckCount, 0) : "—",
                logisticsReady ? MfdStrings.Map.Trucks : "", logisticsReady ? AvState.Ready : AvState.Inert);
        }

        private bool ToggleReady() => options != null && SceneSingleton<DynamicMap>.i != null;

        protected override string AmbientStatus() => !Available
            ? MfdStrings.Map.WaitingForMap
            : selectedPage == FieldsPage ? fieldHint
            : selectedPage == ToolsPage
                ? (MfdMapInteractions.Feedback ?? "")
                : "";
    }
}
