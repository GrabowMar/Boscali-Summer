using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;

namespace BoscaliSummer.Features.Command.Presentation.MapUi;

internal static partial class VanillaMfdRebuild
{
    private sealed class HudPriority
    {
        private static readonly (AvIcon Glyph, string Note)[] ModeSpecs =
        {
            (AvIcon.MapPin, "NAV: the priority set used with weapon safety on. Tap to switch the HUD to it."),
            (AvIcon.Target, "GUN: the priority set used when the active store is a gun. Tap to switch the HUD to it."),
            (AvIcon.Plane, "A2A: the priority set used for stores rated best against air. Tap to switch the HUD to it."),
            (AvIcon.Flame, "A2G: the priority set used for stores rated best against surface. Tap to switch the HUD to it."),
            (AvIcon.Antenna, "EW: the priority set used for anti-radar stores. Tap to switch the HUD to it."),
            (AvIcon.Stack2, "LOG: the priority set used for stores with no combat rating. Tap to switch the HUD to it."),
        };

        private static readonly string[] CategoryNotes =
        {
            "Gate: friendly contacts. Open gives full-size HUD markers, closed shrinks them to a mark.",
            "Gate: hostile contacts. Open gives full-size HUD markers, closed shrinks them to a mark.",
            "Gate: airborne tracks. Open gives full-size HUD markers, closed shrinks them to a mark.",
            "Gate: incoming missiles. Open gives full-size HUD markers, closed shrinks them to a mark.",
            "Gate: ground vehicles. Open gives full-size HUD markers, closed shrinks them to a mark.",
            "Gate: bases and structures. Open gives full-size HUD markers, closed shrinks them to a mark."
        };

        private readonly Action changed;
        private readonly Dictionary<HUDOptions_ToggleButton, string> labels = new Dictionary<HUDOptions_ToggleButton, string>();
        private readonly AvCard modeCard, typesCard;
        private readonly AvSection modeSection, vehicleSection, buildingSection;
        private readonly MfdPagingGrid modes, gates, vehicles, buildings;
        private readonly AvControl vehAll, vehClear, bldAll, bldClear;
        private readonly Func<int, string> modeLabelFn, modeDetailFn, gateLabelFn, gateDetailFn, vehLabelFn, vehDetailFn, bldLabelFn, bldDetailFn;
        private readonly Func<int, bool> modeSelectedFn, gateSelectedFn, vehSelectedFn, bldSelectedFn;
        private readonly Action<int> modeClickFn, gateClickFn, vehClickFn, bldClickFn;
        private readonly Func<int, UnityEngine.Sprite> vehIconFn, bldIconFn;
        private HUDOptions cachedOptions;

        public HudPriority(AvFlow page, Action changed)
        {
            this.changed = changed;
            modeLabelFn = i => i < 6 ? ((HUDOptions.HUDMode)i).ToString() : LabelFor(cachedOptions.listModes[i], "MODE");
            modeSelectedFn = i => cachedOptions.listModes[i] != null && cachedOptions.listModes[i].status;
            modeClickFn = SelectMode;
            modeDetailFn = i => i < ModeSpecs.Length ? ModeSpecs[i].Note : null;
            gateLabelFn = i => NativeCategoryLabel(cachedOptions.listCategories[i], i);
            gateSelectedFn = i => cachedOptions.listCategories[i] != null && cachedOptions.listCategories[i].maximized;
            gateClickFn = ToggleGate;
            gateDetailFn = i => i < CategoryNotes.Length ? CategoryNotes[i] : null;
            vehLabelFn = i => LabelFor(cachedOptions.listVehicleTypes[i], "VEHICLE");
            vehSelectedFn = i => cachedOptions.listVehicleTypes[i] != null && cachedOptions.listVehicleTypes[i].status;
            vehClickFn = ToggleVehicleType;
            vehIconFn = i => DefinitionIcon(cachedOptions.listVehicleTypes[i]);
            vehDetailFn = i => i < VehicleSpecs.Length ? VehicleSpecs[i].HudNote : null;
            bldLabelFn = i => LabelFor(cachedOptions.listBuildingTypes[i], "BUILDING");
            bldSelectedFn = i => cachedOptions.listBuildingTypes[i] != null && cachedOptions.listBuildingTypes[i].status;
            bldClickFn = ToggleBuildingType;
            bldIconFn = i => DefinitionIcon(cachedOptions.listBuildingTypes[i]);
            bldDetailFn = i => i < BuildingSpecs.Length ? BuildingSpecs[i].HudNote : null;

            modeCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "HUD PRIORITY MODE"));
            AvFlow modeFlow = modeCard.Flow;
            modeSection = modeFlow.Section(AvIcon.Focus2, "HUD MODE", "THE SET YOU EDIT");
            modes = AddGrid(modeFlow, 6, 1, pager: false, rowHeight: 56f, tile: true, words: false,
                glyphs: i => i >= 0 && i < ModeSpecs.Length ? ModeSpecs[i].Glyph : AvIcon.Focus2);

            modeFlow.Section(AvIcon.Filter, "HUD GATES", "LIT = FULL MARKER");
            gates = AddGrid(modeFlow, 3, 2, pager: false, rowHeight: 56f, tile: true, words: false,
                glyphs: i =>
                {
                    HUDOptions o = Options;
                    return CategoryGlyph(o != null && o.listCategories != null && i < o.listCategories.Count
                        ? NativeCategoryLabel(o.listCategories[i], i) : "", AvIcon.Filter);
                });

            typesCard = page.Add(new AvCard(page.Content, page.Ticker, page.Inner, "HUD MARKER TYPES"));
            AvFlow typesFlow = typesCard.Flow;
            vehicleSection = typesFlow.Section(AvIcon.ChartArrows, "HUD GROUND TYPES", "LISTED = FULL MARKER");
            vehicles = AddGrid(typesFlow, 5, 2, pager: true, rowHeight: 56f, tile: true,
                glyphs: i => VehicleGlyph(TypeLabel(false, i), i));
            AvControl[] vrow = MakeButtons(typesFlow,
                new ButtonSpec("ALL", () => SetTypes(false, _ => true), AvButtonStyle.Default, AvIcon.CircleCheck,
                    "All: draw every vehicle type on the HUD priority list."),
                new ButtonSpec("AIR DEF", () => SetTypes(false, Only(6, 7, 8, 9)), AvButtonStyle.Default, AvIcon.Radar2,
                    "Air defence: keep only AAA, IR SAM, R SAM and RADAR, and switch every other vehicle type off."),
                new ButtonSpec("ARMOR", () => SetTypes(false, Only(2, 3, 4)), AvButtonStyle.Default, AvIcon.Shield,
                    "Armor: keep only LCV, AFV and MBT, and switch every other vehicle type off."),
                new ButtonSpec("CLEAR", () => SetTypes(false, _ => false), AvButtonStyle.Default, AvIcon.Eraser,
                    "Clear: switch off every vehicle type. The HUD draws no vehicle priority marks."));
            vehAll = vrow[0];
            vehClear = vrow[3];

            buildingSection = typesFlow.Section(AvIcon.BuildingBank, "HUD STRUCTURE TYPES", "LISTED = FULL MARKER");
            buildings = AddGrid(typesFlow, 4, 2, pager: true, rowHeight: 56f, tile: true,
                glyphs: i => BuildingGlyph(TypeLabel(true, i), i));
            AvControl[] brow = MakeButtons(typesFlow,
                new ButtonSpec("ALL", () => SetTypes(true, _ => true), AvButtonStyle.Default, AvIcon.CircleCheck,
                    "All: draw every building type on the HUD priority list, civilians included."),
                new ButtonSpec("STRIKE", () => SetTypes(true, Only(2, 3, 4, 6)), AvButtonStyle.Default, AvIcon.Target,
                    "Strike: keep only RDR, DEP, HGR and AMMO, the strategic strike targets, and switch the rest off."),
                new ButtonSpec("MILITARY", () => SetTypes(true, Only(1, 2, 3, 4, 5, 6)), AvButtonStyle.Default, AvIcon.Shield,
                    "Military: keep every military installation and switch civilian sites off."),
                new ButtonSpec("CLEAR", () => SetTypes(true, _ => false), AvButtonStyle.Default, AvIcon.Eraser,
                    "Clear: switch off every building type. The HUD draws no building priority marks."));
            bldAll = brow[0];
            bldClear = brow[3];
        }

        public void SetShown(bool shown)
        {
            modeCard.SetShown(shown);
            typesCard.SetShown(shown);
        }

        private static HUDOptions Options => SceneSingleton<HUDOptions>.i;

        private static bool Ready(HUDOptions o) => o != null && o.listModes != null && o.listCategories != null &&
                                                    o.listVehicleTypes != null && o.listBuildingTypes != null;

        private static Func<int, bool> Only(params int[] indices) => new HashSet<int>(indices).Contains;

        public void Refresh()
        {
            HUDOptions o = Options;
            bool ready = Ready(o);
            cachedOptions = o;
            modes.SetInteractable(ready);
            gates.SetInteractable(ready);
            vehicles.SetInteractable(ready);
            buildings.SetInteractable(ready);
            if (!ready)
            {
                modeSection.SetCaption("WAITING FOR THE HUD");
                return;
            }

            modeSection.SetCaption(o.currentMode + " · PICKED BY YOUR WEAPON · TAP TO EDIT ANOTHER");
            modes.SetData(o.listModes.Count, modeLabelFn, modeSelectedFn, modeClickFn, details: modeDetailFn);
            gates.SetData(o.listCategories.Count, gateLabelFn, gateSelectedFn, gateClickFn, details: gateDetailFn);
            vehicles.SetData(o.listVehicleTypes.Count, vehLabelFn, vehSelectedFn, vehClickFn, icons: vehIconFn, details: vehDetailFn);
            buildings.SetData(o.listBuildingTypes.Count, bldLabelFn, bldSelectedFn, bldClickFn, icons: bldIconFn, details: bldDetailFn);

            BindTypeSummary(o.listVehicleTypes, vehicleSection, o.currentMode, vehAll, vehClear);
            BindTypeSummary(o.listBuildingTypes, buildingSection, o.currentMode, bldAll, bldClear);
        }

        private void ToggleVehicleType(int i) => ToggleType(false, i);
        private void ToggleBuildingType(int i) => ToggleType(true, i);

        private static void BindTypeSummary(
            List<HUDOptions_ToggleButton> list, AvSection section, HUDOptions.HUDMode mode,
            AvControl allBtn, AvControl clearBtn)
        {
            int count = CountEnabled(list, static b => b.status);
            section.SetCaption(count + "/" + list.Count + " LISTED IN " + mode);
            allBtn.Interactable = count < list.Count;
            clearBtn.Interactable = count > 0;
        }

        private string TypeLabel(bool build, int i)
        {
            HUDOptions o = Options;
            List<HUDOptions_ToggleButton> list = o == null ? null : build ? o.listBuildingTypes : o.listVehicleTypes;
            return list != null && i >= 0 && i < list.Count ? LabelFor(list[i], "") : "";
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

        private static UnityEngine.Sprite DefinitionIcon(HUDOptions_ToggleButton button) =>
            button == null || button.listDefinitions == null || button.listDefinitions.Count == 0 ||
            button.listDefinitions[0] == null ? null : button.listDefinitions[0].mapIcon;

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
    }
}
