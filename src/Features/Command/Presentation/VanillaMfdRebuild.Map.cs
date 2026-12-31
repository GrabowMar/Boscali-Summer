using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>
/// The part of the stock page rebuild that holds the Map page's first tab: 3D relief and camera buttons, range mark and
/// landing zone tools, layers, opacity, symbol size and legend.
/// </summary>
internal static partial class VanillaMfdRebuild
{
    private sealed partial class MapPresenter : Presenter
    {
        private const int NativeLayerCount = 6, OverlayLayerCount = 6, ThreatOverlayIndex = 3, MapTab = 0, FieldsTab = 1;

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
            (MfdStrings.Map.ControlField, AvIcon.Territory),
            (MfdStrings.Map.Operations, AvIcon.Swords),
            (MfdStrings.Map.Sorties, AvIcon.CallDown),
            (MfdStrings.Map.SamCover, AvIcon.Sam),
            (MfdStrings.Map.Industry, AvIcon.BuildingFactory),
            (MfdStrings.Map.SupplyRoutes, AvIcon.Truck),
        };

        private static readonly string[] LayerTips =
        {
            MfdStrings.Tips.MapObjectives, MfdStrings.Tips.MapTargets, MfdStrings.Tips.MapJamming,
            MfdStrings.Tips.MapGrid, MfdStrings.Tips.MapPilots, MfdStrings.Tips.MapAirbases,
        };

        private static readonly string[] OverlayTips =
        {
            MfdStrings.Tips.MapControl, MfdStrings.Tips.MapOperations, MfdStrings.Tips.MapSorties,
            MfdStrings.Tips.MapSam, MfdStrings.Tips.MapIndustry, MfdStrings.Tips.MapSupply,
        };

        private static readonly string[] SatelliteTips = { MfdStrings.Chrome.SatTipTactical, MfdStrings.Chrome.SatTipLogistics, MfdStrings.Chrome.SatTipOps };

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

        private static readonly string[] RuleNames =
            { MfdStrings.Map.ArmedTool, MfdStrings.Chrome.MapRuleOrderGroups, MfdStrings.Map.MoveWing, MfdStrings.Map.Waypoint, MfdStrings.Map.ACardOnTheSpot };

        private readonly MapOptions options;
        private AvSection viewSection, modeSection, selectSection, markSection, displaySection;
        private AvButtons viewBar, selectBar;
        private AvControl[] markTools, viewTools;
        private CursorReadoutPart cursorPart;
        private MarkReadoutPart markReadout;
        private int lastRule = -1, selectedPage;
        private string lastMarkCaption = "", lastSelCaption = "";

        private LayerTileGrid layers, overlays, hover, sizes;
        private AvControl reliefToggle, terrainToggle, presetAll, presetNone, plotInk;
        private OpacitySliderPart terrainSlider, overlaySlider, traySlider;
        private AvStatRow layerStats;
        private SymbolKey symbols;
        private bool? satelliteLayout;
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
                    if (satelliteLayout == true)
                    {
                        var mode = (SatelliteMode)i;
                        SatelliteOverlay.SetMode(mode);
                        if (mode == SatelliteMode.Ops) SatelliteOverlay.SetOpsMask(15);
                    }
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
            (AvIcon.Map2, MfdStrings.Rail.Map),
            (AvIcon.Runway, MfdStrings.Chrome.MapTabAirfields),
        };

        private bool Available => options != null && SceneSingleton<DynamicMap>.i != null;
        private static ComMapOverlay Overlay => ComMapOverlay.Active;
        private static LogisticsMapOverlay Logistics => LogisticsMapOverlay.Active;

        protected override void BuildContent()
        {
            Console.SetTabTip(0, MfdStrings.Chrome.MapTabTip);
            Console.SetTabTip(1, MfdStrings.Chrome.AirfieldsTabTip);
            cursorPart = new CursorReadoutPart(Console.Root);
            Console.HeaderRight(cursorPart, 176f);
            BuildMapPage(CreatePage());
            BuildFields(CreatePage());
        }

        public override void OnParked() => ResetUiState();

        public override void OnRestored()
        {
            ResetUiState();
            RequestRefresh();
        }

        private void ResetUiState()
        {
            satelliteLayout = null;
            lastRule = -1;
            lastMarkCaption = string.Empty;
            lastSelCaption = string.Empty;
            nextFieldRefresh = 0f;
            if (viewTools != null)
            {
                for (int i = 0; i < viewTools.Length; i++) viewTools[i].Latched = false;
            }
            if (markTools != null)
            {
                for (int i = 0; i < markTools.Length; i++) markTools[i].Latched = false;
            }
        }

        protected override void OnPageChanged(int index)
        {
            selectedPage = index;
            if (index == FieldsTab) nextFieldRefresh = 0f;
            RequestRefresh();
        }

        private void BuildMapPage(AvFlow page)
        {
            // 1. Camera & View
            viewSection = page.Section(AvIcon.Focus2, MfdStrings.Map.View, "");
            viewBar = page.Buttons(
                new AvControl.Spec(MfdStrings.Map.NorthUp, ReliefNavigator.North, AvButtonStyle.Default, AvIcon.CurrentLocation),
                new AvControl.Spec(MfdStrings.Map.Top3d, ReliefNavigator.TogglePerspective, AvButtonStyle.Toggle, AvIcon.Eye),
                new AvControl.Spec(MfdStrings.Map.FitMap, FitActiveMap, AvButtonStyle.Default, AvIcon.Maximize),
                new AvControl.Spec(MfdStrings.Map.FollowLabel, FollowActiveMap, AvButtonStyle.Toggle, AvIcon.Plane),
                new AvControl.Spec(MfdStrings.Map.Wasd, ReliefNavigator.ToggleFly, AvButtonStyle.Toggle, AvIcon.AdjustmentsHorizontal));
            viewTools = viewBar.Controls;
            AvTip.Set(viewTools[0].Rect, MfdStrings.Chrome.MapTipNorthUp);
            AvTip.Set(viewTools[1].Rect, MfdStrings.Chrome.MapTipTilt);
            AvTip.Set(viewTools[2].Rect, MfdStrings.Chrome.MapTipFit);
            AvTip.Set(viewTools[3].Rect, MfdStrings.Chrome.MapTipFollow);
            AvTip.Set(viewTools[4].Rect, MfdStrings.Chrome.MapTipFly);

            // 2. Chart Mode & Game Layers
            modeSection = page.Section(AvIcon.LayersSubtract, MfdStrings.Map.MapViews, "");
            AvControl[] modeToggles = MakeButtons(page,
                new AvControl.Spec(MfdStrings.Settings.Value3dRelief, ToggleReliefMode, AvButtonStyle.Toggle, AvIcon.Map2),
                new AvControl.Spec(MfdStrings.Settings.TerrainImage, ToggleTerrainImage, AvButtonStyle.Toggle, AvIcon.World));
            reliefToggle = modeToggles[0];
            terrainToggle = modeToggles[1];
            AvTip.Set(reliefToggle.Rect, MfdStrings.Chrome.MapTipRelief);
            AvTip.Set(terrainToggle.Rect, MfdStrings.Chrome.MapTipTerrainImg);

            overlays = page.Add(new LayerTileGrid(page.Content, 3, OverlayLayerCount, i => OverlaySpecs[i].Glyph));
            layers = page.Add(new LayerTileGrid(page.Content, 3, NativeLayerCount,
                i => LayerSpecs[Mathf.Clamp(i, 0, LayerSpecs.Length - 1)].Glyph));
            for (int i = 0; i < LayerTips.Length; i++) layers.SetTip(i, LayerTips[i]);
            layerStats = AvStatRow.AddTo(page, MfdStrings.Map.Control, MfdStrings.Map.Industry, MfdStrings.Map.Convoys);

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
            AvTip.Set(presetAll.Rect, MfdStrings.Tips.MapAllOn);
            AvTip.Set(presetNone.Rect, MfdStrings.Tips.MapHideAll);
            AvTip.Set(presetRow[2].Rect, MfdStrings.Chrome.MapTipDefaults);
            AvTip.Set(plotInk.Rect, MfdStrings.Chrome.MapTipPlotInk);

            terrainSlider = page.Add(new OpacitySliderPart(page.Content, MfdStrings.Chrome.MapTerrainOpacity, 0.10f, 1.0f,
                () => CommandSettings.Current != null ? CommandSettings.Current.MapTerrainOpacity.Value : 1f,
                v =>
                {
                    if (CommandSettings.Current == null) return;
                    CommandSettings.Current.MapTerrainOpacity.Value = v;
                    CommandOverlayState.NotifyAppearanceChanged();
                }));
            AvTip.Set(terrainSlider.Rect, MfdStrings.Chrome.MapTipTerrainOpacity);
            overlaySlider = page.Add(new OpacitySliderPart(page.Content, MfdStrings.Chrome.MapOverlayOpacity, 0.10f, 1.0f,
                () => CommandSettings.Current != null ? CommandSettings.Current.OverlayOpacity.Value : 0.35f,
                v =>
                {
                    if (CommandSettings.Current != null) CommandSettings.Current.OverlayOpacity.Value = v;
                }));
            AvTip.Set(overlaySlider.Rect, MfdStrings.Chrome.MapTipOverlayOpacity);
            traySlider = page.Add(new OpacitySliderPart(page.Content, MfdStrings.Chrome.MapTrayOpacity, 0.0f, 1.0f,
                () => CommandSettings.Current != null ? CommandSettings.Current.MapTrayOpacity.Value : 0.15f,
                v =>
                {
                    if (CommandSettings.Current == null) return;
                    CommandSettings.Current.MapTrayOpacity.Value = v;
                    CommandOverlayState.NotifyAppearanceChanged();
                }));
            AvTip.Set(traySlider.Rect, MfdStrings.Chrome.MapTipTrayOpacity);

            displaySection = page.Section(AvIcon.Eye, MfdStrings.Map.Display, MfdStrings.Map.HoverReadoutSymbolScale);
            hover = page.Add(new LayerTileGrid(page.Content, 4, HoverSpecs.Length,
                i => HoverSpecs[Mathf.Clamp(i, 0, HoverSpecs.Length - 1)].Glyph));
            sizes = page.Add(new LayerTileGrid(page.Content, 3, SizeSpecs.Length,
                i => SizeSpecs[Mathf.Clamp(i, 0, SizeSpecs.Length - 1)].Glyph));
            AvTip.Set(hover.Rect, MfdStrings.Chrome.MapTipHover);
            AvTip.Set(sizes.Rect, MfdStrings.Chrome.MapTipSizes);

            // 3. Fix & Selection
            markSection = page.Section(AvIcon.Designator, MfdStrings.Map.Mark, "");
            var markCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner));
            AvFlow mf = markCard.Flow;
            markReadout = mf.Add(new MarkReadoutPart(mf.Content));
            markTools = MakeButtons(mf,
                new AvControl.Spec(MfdStrings.Map.Range, () => ArmMark(MfdMapInteractions.MarkTool.Range), AvButtonStyle.Toggle, AvIcon.Ruler2),
                new AvControl.Spec(MfdStrings.Map.LandingZoneLabel, () => ArmMark(MfdMapInteractions.MarkTool.Zone), AvButtonStyle.Toggle, AvIcon.Parachute),
                new AvControl.Spec(MfdStrings.Map.CopyFix, () => ArmMark(MfdMapInteractions.MarkTool.Fix), AvButtonStyle.Toggle, AvIcon.Copy),
                new AvControl.Spec(MfdStrings.Map.ClearLabel, () => { MfdMapInteractions.ClearMarks(); RequestRefresh(); }, AvButtonStyle.Default, AvIcon.Eraser));
            AvTip.Set(markTools[0].Rect, MfdStrings.Chrome.MapTipMarkRange);
            AvTip.Set(markTools[1].Rect, MfdStrings.Chrome.MapTipMarkZone);
            AvTip.Set(markTools[2].Rect, MfdStrings.Chrome.MapTipMarkFix);
            AvTip.Set(markTools[3].Rect, MfdStrings.Chrome.MapTipMarkClear);

            selectSection = page.Section(AvIcon.Target, MfdStrings.Map.Select, "");
            selectBar = page.Buttons(
                new AvControl.Spec(MfdStrings.Map.FrameLabel, MfdMapInteractions.FrameSelection, AvButtonStyle.Default, AvIcon.Focus2),
                new AvControl.Spec(MfdStrings.Map.SameTypeLabel, MfdMapInteractions.SelectSameType, AvButtonStyle.Default, AvIcon.Filter),
                new AvControl.Spec(MfdStrings.Map.ClearLabel, MfdMapInteractions.ClearSelectionTool, AvButtonStyle.Default, AvIcon.Eraser));
            AvTip.Set(selectBar.Controls[0].Rect, MfdStrings.Chrome.TipFrameSelection);
            AvTip.Set(selectBar.Controls[1].Rect, MfdStrings.Chrome.TipSelectSameType);
            AvTip.Set(selectBar.Controls[2].Rect, MfdStrings.Chrome.TipClearSelection);

            symbols = page.Add(new SymbolKey(page.Content));
        }

        private void FitActiveMap()
        {
            if (MfdTerrainRelief.IsDrawing) { ReliefNavigator.Fit(); RequestRefresh(); return; }
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            if (map == null) return;
            map.SetZoomLevel(1f);
            MapFocus.To(0f, 0f, false);
            RequestRefresh();
        }

        private void FollowActiveMap()
        {
            if (MfdTerrainRelief.IsDrawing) { ReliefNavigator.ToggleFollow(); RequestRefresh(); return; }
            if (GameManager.GetLocalAircraft(out Aircraft own) && own != null && !own.disabled)
            {
                GlobalPosition p = own.GlobalPosition();
                if (float.IsFinite(p.x) && float.IsFinite(p.z)) MapFocus.To(p.x, p.z, false);
            }
            RequestRefresh();
        }

        private void ToggleReliefMode()
        {
            var s = CommandSettings.Current;
            if (s == null) return;
            if (!s.MapTerrainImage.Value) s.MapTerrainImage.Value = true;
            s.MapRelief3D.Value = !s.MapRelief3D.Value;
            satelliteLayout = null;
            CommandOverlayState.NotifyAppearanceChanged();
            RequestRefresh();
        }

        private void ToggleTerrainImage()
        {
            var s = CommandSettings.Current;
            if (s == null) return;
            s.MapTerrainImage.Value = !s.MapTerrainImage.Value;
            satelliteLayout = null;
            CommandOverlayState.NotifyAppearanceChanged();
            RequestRefresh();
        }

        private void ArmMark(MfdMapInteractions.MarkTool tool)
        {
            MfdMapInteractions.ArmMark(tool);
            RequestRefresh();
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
            1 => WarState.Available && CommandOverlayState.WarLayerEnabled && CommandOverlayState.WarLayerOperation,
            2 => WarState.Available && CommandOverlayState.WarLayerEnabled && CommandOverlayState.WarLayerSorties,
            ThreatOverlayIndex => CommandSettings.Current != null && CommandSettings.Current.ThreatHeat != null && CommandSettings.Current.ThreatHeat.Value,
            4 => Logistics != null && Logistics.IndustryVisible,
            5 => Logistics != null && Logistics.SupplyVisible,
            _ => false,
        };

        private void SetOverlayLayer(int index, bool visible)
        {
            switch (index)
            {
                case 0:
                    if (Overlay != null) Overlay.SetControlFieldVisible(visible);
                    break;
                case 1:
                    if (WarState.Available)
                    {
                        if (visible && !CommandOverlayState.WarLayerEnabled)
                            CommandOverlayState.SetWarLayerEnabled(true);
                        CommandOverlayState.SetWarLayerOperation(visible);
                    }
                    break;
                case 2:
                    if (WarState.Available)
                    {
                        if (visible && !CommandOverlayState.WarLayerEnabled)
                            CommandOverlayState.SetWarLayerEnabled(true);
                        CommandOverlayState.SetWarLayerSorties(visible);
                    }
                    break;
                case ThreatOverlayIndex:
                    if (CommandSettings.Current != null && CommandSettings.Current.ThreatHeat != null)
                        CommandSettings.Current.ThreatHeat.Value = visible;
                    break;
                case 4:
                    if (Logistics != null) Logistics.SetIndustryVisible(visible);
                    break;
                case 5:
                    if (Logistics != null) Logistics.SetSupplyVisible(visible);
                    break;
            }
        }

        private bool OverlayReady(int index) => index switch
        {
            0 => Overlay != null && Overlay.LayersAvailable,
            1 => WarState.Available,
            2 => WarState.Available,
            ThreatOverlayIndex => CommandSettings.Current != null && CommandSettings.Current.ThreatHeat != null,
            4 => Logistics != null && Logistics.Available,
            5 => Logistics != null && Logistics.Available,
            _ => false,
        };

        private void SetAllLayers(bool visible)
        {
            if (Available)
            {
                for (int i = 0; i < NativeLayerCount; i++)
                    if (NativeLayer(i) != visible) ToggleNativeLayer(i);
                if (MfdTerrainRelief.IsDrawing)
                {
                    SatelliteOverlay.SetTacticalLayers(visible, visible);
                    SetOverlayLayer(ThreatOverlayIndex, visible);
                }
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
                if (MfdTerrainRelief.IsDrawing)
                {
                    SatelliteOverlay.ResetViews();
                    SetOverlayLayer(ThreatOverlayIndex, false);
                }
                else for (int i = 0; i < OverlayLayerCount; i++)
                    if (OverlayReady(i)) SetOverlayLayer(i, i != ThreatOverlayIndex);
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

        private sealed class OpacitySliderPart : AvPart
        {
            private const float RowH = 26f, TrackH = 6f, ThumbW = 4f, ThumbH = 14f;
            private readonly AvFrame track, fill, thumb;
            private readonly TMP_Text label, valText;
            private readonly float min, max;
            private readonly Func<float> getter;
            private readonly Action<float> setter;
            private bool dragging, hovered, focused;

            public OpacitySliderPart(RectTransform parent, string title, float min, float max, Func<float> getter, Action<float> setter)
            {
                this.min = min;
                this.max = max;
                this.getter = getter;
                this.setter = setter;
                Rect = AvLay.Child(parent, "Slider " + title);
                label = AvText.Make(Rect, "Label", AvTextRole.ProseSmall, title, TextAlignmentOptions.MidlineLeft);
                AvText.Fit(label, false);
                valText = AvText.Make(Rect, "Val", AvTextRole.DataSmall, "100%", TextAlignmentOptions.MidlineRight);
                AvText.Fit(valText, false);
                track = AvFrame.Add(Rect, "Track", default);
                track.Radius = 0f; track.Stroke = 1f; track.Bracket = 0f; track.Recessed = true;
                fill = AvFrame.Add(track.rectTransform, "Fill", default);
                fill.Radius = 0f; fill.Stroke = 0f; fill.Bracket = 0f;
                fill.raycastTarget = false;
                thumb = AvFrame.Add(Rect, "Thumb", default);
                thumb.Radius = 0f; thumb.Stroke = 1f; thumb.Bracket = 0f;
                thumb.raycastTarget = false;

                AvHit hit = AvHit.On(track);
                hit.Hover = h => { hovered = h; Restyle(); };
                hit.FocusChanged = f => { focused = f; Restyle(); };
                hit.Adjust = dir =>
                {
                    float cur = getter != null ? Mathf.Clamp(getter(), min, max) : max;
                    float next = Mathf.Clamp(Mathf.Round((cur + (dir > 0f ? 0.05f : -0.05f)) * 20f) / 20f, min, max);
                    setter?.Invoke(next);
                    Sync();
                };
                hit.Press = p => { dragging = p; if (p) SetFromPointer(Input.mousePosition); Restyle(); };
                hit.Click = e => { if (e.button == PointerEventData.InputButton.Left) SetFromPointer(e.position); };
                var drag = track.gameObject.AddComponent<SliderDrag>();
                drag.OnDragPoint = SetFromPointer;
                Sync();
                Restyle();
            }

            private void SetFromPointer(Vector2 screen)
            {
                Camera cam = MapUiPointer.UiCamera(track.canvas);
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(track.rectTransform, screen, cam, out Vector2 local)) return;
                Rect r = track.rectTransform.rect;
                if (r.width <= 1f) return;
                float t = Mathf.Clamp01((local.x - r.xMin) / r.width);
                float next = Mathf.Round(Mathf.Lerp(min, max, t) * 20f) / 20f;
                setter?.Invoke(next);
                Sync();
            }

            public void Sync()
            {
                float v = getter != null ? Mathf.Clamp(getter(), min, max) : max;
                float t = Mathf.InverseLerp(min, max, v);
                AvText.Set(valText, AvNum.Percent(v, 0));
                RectTransform fr = fill.rectTransform;
                fr.anchorMin = Vector2.zero;
                fr.anchorMax = new Vector2(t, 1f);
                fr.offsetMin = fr.offsetMax = Vector2.zero;
                Rect tr = track.rectTransform.rect;
                float tx = track.rectTransform.anchoredPosition.x;
                float tw = track.rectTransform.sizeDelta.x;
                if (tw > 1f)
                    AvLay.Place(thumb.rectTransform, tx + tw * t - ThumbW * 0.5f, (RowH - ThumbH) * 0.5f, ThumbW, ThumbH);
                else if (tr.width > 1f)
                    AvLay.Place(thumb.rectTransform, tx + tr.width * t - ThumbW * 0.5f, (RowH - ThumbH) * 0.5f, ThumbW, ThumbH);
            }

            public override float Measure(float width) => RowH;

            public override void Place(AvSlot s)
            {
                base.Place(s);
                float valW = 46f;
                float labelW = Mathf.Clamp(s.W * 0.46f, 110f, 196f);
                float trackX = labelW + 8f;
                float trackW = Mathf.Max(40f, s.W - trackX - valW - 6f);
                AvLay.Place(label.rectTransform, 0f, 0f, labelW, RowH);
                AvLay.Place(track.rectTransform, trackX, (RowH - TrackH) * 0.5f, trackW, TrackH);
                AvLay.Place(valText.rectTransform, s.W - valW, 0f, valW, RowH);
                Sync();
            }

            public override void Restyle()
            {
                bool hot = dragging || hovered || focused;
                label.color = hot ? AvInk.Ink : AvInk.Dim;
                valText.color = hot ? AvInk.Select : AvInk.Ink;
                track.Paint(GlassKit.Sunken(), focused ? GlassKit.Select() : GlassKit.Hairline());
                fill.Paint(dragging ? GlassKit.Picked() : GlassKit.Select(), Color.clear);
                thumb.Paint(hot ? GlassKit.Select() : AvInk.Ink, AvInk.Ground.WithAlpha(0.8f));
            }

            private sealed class SliderDrag : MonoBehaviour, IDragHandler
            {
                public Action<Vector2> OnDragPoint;
                public void OnDrag(PointerEventData eventData) => OnDragPoint?.Invoke(eventData.position);
            }
        }

        private sealed class CursorReadoutPart : AvPart
        {
            private readonly TMP_Text caption, fix;

            public CursorReadoutPart(RectTransform parent)
            {
                Rect = AvLay.Child(parent, "CursorReadout");
                caption = AvText.Make(Rect, "Caption", AvTextRole.Micro, MfdStrings.Map.Cursor, TextAlignmentOptions.Right);
                fix = AvText.Make(Rect, "Fix", AvTextRole.DataStrong, MfdStrings.Chrome.MapCursorNoFix, TextAlignmentOptions.Right);
                Restyle();
            }

            public void Sync(DynamicMap map)
            {
                GlobalPosition? cursor = MfdMapInteractions.Cursor;
                AvText.Set(fix, cursor.HasValue ? GlassKit.FormatGridFix(map, cursor.Value) : MfdStrings.Chrome.MapCursorNoFix);
                fix.color = cursor.HasValue ? AvStyleHost.FuiInk("ink", AvInk.Ink) : AvInk.Muted;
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
                    if (Owner != null) Owner.RequestRelayout();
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
                    AvLay.Place(values[0], pad, 0f, inner, 30f);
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
            private static int Columns(float width) => Mathf.Clamp(Mathf.FloorToInt((width - 2f * Inset) / 72f), 1, 6);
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

            private static int ChartColumns(float width) => Mathf.Clamp(Mathf.FloorToInt((width - 2f * Inset) / 116f), 1, 4);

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
                frame.Paint(Color.clear, Color.clear);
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
            private const float TileH = 34f, Gap = 5f;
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
                    TMP_Text icon = AvIcons.Make(r, glyph, 15f, Color.white);
                    TMP_Text label = AvText.Make(r, "Label", AvTextRole.Prose, "", TextAlignmentOptions.MidlineLeft);
                    AvText.Fit(label, true);

                    var item = new TileItem { Root = r, Frame = f, Icon = icon, Label = label };
                    AvHit hit = AvHit.On(f);
                    hit.Hover = h => { item.Hovered = h; PaintItem(item); };
                    hit.Click = e =>
                    {
                        if (e.button == PointerEventData.InputButton.Left && item.Enabled)
                            clickFn?.Invoke(idx);
                    };
                    item.Hit = hit;
                    items[i] = item;
                }
                Restyle();
            }

            public void SetTip(int i, string text) => AvTip.Set(items[i].Frame.rectTransform, text);
            public void SetGlyph(int i, AvIcon glyph) => AvIcons.Set(items[i].Icon, glyph, 15f);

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
                    AvLay.Place(item.Icon.rectTransform, 8f, (TileH - 15f) * 0.5f, 15f, 15f);
                    AvLay.Place(item.Label.rectTransform, 29f, 0f, Mathf.Max(1f, w - 34f), TileH);
                }
            }

            private static void PaintItem(TileItem item) =>
                GlassKit.Toggle(item.Frame, item.Label, item.Icon, item.Lit, item.Hovered, item.Enabled);

            public override void Restyle()
            {
                for (int i = 0; i < capacity; i++) PaintItem(items[i]);
            }
        }

        protected override void RefreshContent()
        {
            bool available = cachedAvailable = Available;
            DynamicMap map = SceneSingleton<DynamicMap>.i;
            cursorPart?.Sync(map);
            if (selectedPage == FieldsTab) { RefreshFields(map); return; }
            if (selectedPage != MapTab) return;

            bool relief = MfdTerrainRelief.IsDrawing;
            CommandSettings cs = CommandSettings.Current;
            bool reliefPref = cs != null && cs.MapRelief3D != null && cs.MapRelief3D.Value;
            bool terrainPref = cs == null || cs.MapTerrainImage == null || cs.MapTerrainImage.Value;
            reliefToggle.Latched = reliefPref;
            terrainToggle.Latched = terrainPref;

            // Camera & View (always visible; relief-only controls disable cleanly on flat map)
            viewSection.SetCaption(relief ? (ReliefNavigator.IsTopDown ? MfdStrings.Map.TopDownChart : MfdStrings.Map.Tilted3dRelief) : MfdStrings.Map.Value3dReliefOffLabel);
            viewTools[0].Interactable = relief;
            viewTools[1].Interactable = relief;
            viewTools[1].Latched = relief && !ReliefNavigator.IsTopDown;
            viewTools[2].Interactable = available;
            viewTools[3].Interactable = available && GameManager.GetLocalAircraft(out Aircraft ownAc) && ownAc != null && !ownAc.disabled;
            viewTools[3].Latched = relief && ReliefNavigator.Following;
            viewTools[4].Interactable = relief;
            viewTools[4].Latched = relief && ReliefNavigator.Flying;

            // Fix & Selection (always visible, zero cornerChrome hide/stuck state)
            int rule = map != null ? (int)MfdMapInteractions.RightRule(map) : (int)MapRightClick.Card;
            if (rule != lastRule)
            {
                lastRule = rule;
                AvTip.Set(selectSection.Rect, MfdStrings.Chrome.MapSelectSectionTip(RuleNames[Mathf.Clamp(rule, 0, RuleNames.Length - 1)]));
            }
            int sel = map != null && map.selectedIcons != null ? map.selectedIcons.Count : 0;
            string selCaption = MfdStrings.Map.Selected(sel);
            if (selCaption != lastSelCaption)
            {
                lastSelCaption = selCaption;
                selectSection.SetCaption(sel > 0 ? selCaption : "");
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

            // Chart Mode & Game Layers
            modeSection.SetCaption(relief ? SatelliteConsole.Title(SatelliteOverlay.Mode) : MfdStrings.Map.TheaterOverlays);
            if (satelliteLayout != relief)
            {
                satelliteLayout = relief;
                symbols.SetSatellite(relief);
                layerStats.SetShown(!relief);
                hover.SetShown(!relief);
                displaySection.SetCaption(relief ? MfdStrings.Map.SymbolScale : MfdStrings.Map.HoverReadoutSymbolScale);
                for (int i = 0; i < (relief ? SatelliteConsole.ModeCount : OverlayLayerCount); i++)
                {
                    overlays.SetGlyph(i, relief ? SatelliteConsole.Icon((SatelliteMode)i) : OverlaySpecs[i].Glyph);
                    overlays.SetTip(i, relief ? SatelliteTips[i] : OverlayTips[i]);
                }
            }

            int visible = 0, enabled = NativeLayerCount;
            for (int i = 0; i < NativeLayerCount; i++)
                if (available && NativeLayer(i)) visible++;
            if (relief)
            {
                enabled += 3;
                if (SatelliteOverlay.RoadsOn) visible++;
                if (SatelliteOverlay.SensorsOn) visible++;
                if (OverlayLayer(ThreatOverlayIndex)) visible++;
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
            overlays.SetData(relief ? SatelliteConsole.ModeCount : OverlayLayerCount, overlayLabelFn, overlaySelectedFn, overlayClickFn, overlayReadyFn);
            if (!relief) hover.SetData(HoverSpecs.Length, hoverLabelFn, hoverSelectedFn, hoverClickFn, availableFn);
            sizes.SetData(SizeSpecs.Length, sizeLabelFn, sizeSelectedFn, sizeClickFn, availableFn);
            presetAll.Interactable = available && visible < enabled;
            presetNone.Interactable = available && visible > 0;

            bool plotActive = CommsState.PlotScreen.Available && CommsState.PlotScreen.On;
            plotInk.Interactable = plotActive;
            plotInk.Latched = plotActive && CommsState.PlotScreen.ShowOnMap;

            terrainSlider.Sync();
            overlaySlider.Sync();
            traySlider.Sync();

            if (relief) return;

            ComMapOverlay source = Overlay;
            LogisticsMapOverlay logisticsSource = Logistics;
            bool overlaysReady = available && source != null && source.LayersAvailable;
            bool logisticsReady = available && logisticsSource != null && logisticsSource.Available &&
                (logisticsSource.IndustryVisible || logisticsSource.SupplyVisible);
            layerStats.Set(0, overlaysReady ? (source.HasControlData ? MfdStrings.Map.Live : MfdStrings.Map.NoData) : "—", "",
                !overlaysReady ? AvState.Inert : source.HasControlData ? AvState.Ready : AvState.Caution);
            layerStats.Set(1, logisticsReady ? AvNum.Fixed(logisticsSource.SiteCount, 0) : "—",
                logisticsReady ? MfdStrings.Map.ToFront(AvNum.Fixed(logisticsSource.RouteCount, 0)) : "",
                logisticsReady ? AvState.Ready : AvState.Inert);
            layerStats.Set(2, logisticsReady ? AvNum.Fixed(logisticsSource.TruckCount, 0) : "—",
                logisticsReady ? MfdStrings.Map.Trucks : "", logisticsReady ? AvState.Ready : AvState.Inert);
        }

        private bool ToggleReady() => options != null && SceneSingleton<DynamicMap>.i != null;

        protected override string AmbientStatus() => !Available
            ? MfdStrings.Map.WaitingForMap
            : selectedPage == FieldsTab ? fieldHint
            : selectedPage == MapTab
                ? (MfdMapInteractions.Feedback ?? "")
                : "";
    }
}
