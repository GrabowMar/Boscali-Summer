using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command;

/// <summary>
/// Binds the config entries of the Command extension and their settings rows: map layers, relief, mouse behaviour, quick
/// map key (V), news ticker, terrain ghost, TGT presets and their keys.
/// </summary>
internal sealed class CommandSettings
{
    internal static CommandSettings Current { get; private set; }

    internal UiSettings Ui { get; }

    public ConfigEntry<bool> Enabled { get; }
    public ConfigEntry<bool> ExpandedMapUi { get; }
    public ConfigEntry<bool> FrontlinesOverlay { get; }
    public ConfigEntry<bool> FrontlineTrace { get; }
    public ConfigEntry<bool> StrOverlayFronts { get; }
    public ConfigEntry<bool> StrOverlayOperation { get; }
    public ConfigEntry<bool> StrOverlaySorties { get; }
    public ConfigEntry<bool> ThreatHeat { get; }
    public ConfigEntry<bool> MapRoads { get; }
    public ConfigEntry<float> OverlayOpacity { get; }
    public ConfigEntry<int> GridCellSizeMetres { get; }
    public ConfigEntry<float> GridRefreshInterval { get; }

    public ConfigEntry<bool> MapTerrainImage { get; }
    public ConfigEntry<bool> MapIndustry { get; }
    public ConfigEntry<bool> MapSupplyRoutes { get; }
    public ConfigEntry<bool> MapRelief3D { get; }
    public ConfigEntry<bool> MapSymbology { get; }
    public ConfigEntry<bool> MapMinis3D { get; }
    public ConfigEntry<bool> MapLeftDragBox { get; }
    public ConfigEntry<bool> MapClickAdds { get; }
    public ConfigEntry<bool> MapCursor { get; }
    public ConfigEntry<bool> ExpandSelection { get; }
    public ConfigEntry<MapBoxSide> MapBoxSide { get; }
    public ConfigEntry<bool> MapRightDragTurns { get; }
    public ConfigEntry<bool> MapDoubleClickZoom { get; }
    public ConfigEntry<float> MapTurnSensitivity { get; }
    public ConfigEntry<float> MapZoomStep { get; }
    public ConfigEntry<float> MapTerrainOpacity { get; }
    public ConfigEntry<float> MapTrayOpacity { get; }

    public ConfigEntry<bool> NewsTickerEnabled { get; }
    public ConfigEntry<float> NewsTickerSpeed { get; }

    public ConfigEntry<bool> TargetPresetWheel { get; }
    public ConfigEntry<string> TargetPresets { get; }
    public ConfigEntry<string> TargetPresetSlots { get; }
    public ConfigEntry<KeyCode> TargetPresetKey1 { get; }
    public ConfigEntry<KeyCode> TargetPresetKey2 { get; }
    public ConfigEntry<KeyCode> TargetPresetKey3 { get; }
    public ConfigEntry<bool> TargetWeaponOnly { get; }
    public ConfigEntry<int> TargetRangeKm { get; }

    public ConfigEntry<float> TerrainGhost { get; }
    public ConfigEntry<KeyCode> MapHoldKey { get; }
    public ConfigEntry<float> QuickMapSize { get; }
    public ConfigEntry<float> QuickMapOpacity { get; }
    public ConfigEntry<bool> QuickMapNorthUp { get; }
    public ConfigEntry<bool> QuickMapOverlays { get; }

    internal static void Bind(ModuleContext ctx, CommandSettings settings) =>
        ctx.BindState(
            () => Current = settings,
            () => { if (ReferenceEquals(Current, settings)) Current = null; });

    internal static ConfigEntry<bool> BindEnabled(SettingsSection section) =>
        section.Toggle("Enabled", true,
            "Enable the Tactical STR Panel and map tactical overlays.");

    public CommandSettings(ModuleContext ctx, ConfigEntry<bool> enabledEntry = null)
    {
        Ui = ctx.Registry.Ui;
        SettingsSection s = ctx.Settings("Command");

        ExpandedMapUi = s.Toggle("ExpandedMapUi", true,
            "Legacy setting retained for config compatibility. The expanded tactical display is always enabled.");
        ExpandedMapUi.Value = true;
        ExpandedMapUi.SettingChanged += (_, __) => { if (!ExpandedMapUi.Value) ExpandedMapUi.Value = true; };

        Enabled = enabledEntry ?? BindEnabled(s);
        FrontlinesOverlay = s.Toggle("FrontlinesOverlay", true,
            "Render the sector control tint over the tactical map. The MAP bezel's CONTROL FIELD layer switches it in game.");
        FrontlineTrace = s.Toggle("FrontlineTrace", true,
            "Draw the front line trace above the control tint. Only drawn while the control field is on; the MAP bezel's FRONT LINE layer switches it in game.");
        StrOverlayFronts = s.Toggle("StrOverlayFronts", true,
            "STR layer on the expanded map: platform badges with lane bars and the proposal tags. The layer plate's FRONTS switch changes it in game.");
        StrOverlayOperation = s.Toggle("StrOverlayOperation", true,
            "STR layer on the expanded map: the main effort's ring, axis and ground groups, and the reinforcement route once a wave desk reports a depot. None does in this build. The layer plate's OPERATION switch changes it in game.");
        StrOverlaySorties = s.Toggle("StrOverlaySorties", true,
            "STR layer on the expanded map: the sorties tied to the operation, and enemy command posts. This build ties no sortie and reports no post yet. The layer plate's SORTIES switch changes it in game.");
        ThreatHeat = s.Toggle("ThreatHeat", true,
            "On the MAP relief, the hovered unit's sensor (solid) and weapon (dashed) ranges drawn on the terrain in place of the stock flat circles. The MAP bezel's HOVER RANGES layer switches it in game.");
        MapRoads = s.Toggle("MapRoads", false,
            "On the MAP relief, the game's road network drawn as amber lines on the terrain. The MAP bezel's ROADS layer switches it in game.");
        OverlayOpacity = s.Entry("OverlayOpacity", 0.35f,
            "Alpha opacity of the rasterized tactical map modes (0.1 = faint, 1.0 = solid).",
            new AcceptableValueRange<float>(0.1f, 1.0f));
        GridCellSizeMetres = s.Entry("GridCellSizeMetres", 1000,
            "Advanced: tactical sector cell size in metres. 1000 matches the map's own base grid squares (the 10 km major squares are 10000). Applied when the module initializes; very large theaters coarsen it in powers of two.",
            new AcceptableValueRange<int>(250, 10000));
        GridRefreshInterval = s.ClientLevel("GridRefreshInterval", 0.75f,
            "Seconds between influence grid texture updates while the map is open (0.75s default).",
            0.2f, 2.0f, 0.1f, MfdStrings.Settings.SectorRefresh,
            "How often the map's sector grid updates. Longer intervals reduce CPU work. Default: 0.75 s.",
            SettingsTab.Performance, "MAP GRID", v => AvNum.Seconds(v, 1));

        MapTerrainImage = s.ClientToggle("MapTerrainImage", true,
            "Display satellite terrain map image under tactical overlays.",
            MfdStrings.Settings.TerrainImage, "Show the satellite terrain beneath map symbols.",
            out ClientSettingToggle terrainRow, SettingsTab.Map, "MAP CONSOLE");
        MapRelief3D = s.ClientToggle("MapRelief3D", true,
            "Show satellite imagery over the map's terrain with projected unit symbols and selectable overlays.",
            MfdStrings.Settings.Value3dRelief, "Satellite imagery, unit contacts and thematic layers. Orbit or tilt to inspect the terrain.",
            out ClientSettingToggle reliefRow, SettingsTab.Map, "MAP CONSOLE", requires: terrainRow,
            gate: () => MapTerrainImage.Value ? null : "Turn on terrain image first.");
        NewsTickerEnabled = s.ClientToggle("NewsTicker", true,
            "Display the scrolling frontline news and theater dispatch marquee above the tactical map.",
            MfdStrings.Settings.NewsTicker, "Show theater dispatches above the map.",
            SettingsTab.Map, "MAP CONSOLE");
        NewsTickerSpeed = s.Entry("NewsTickerSpeed", 45f,
            "Scrolling speed of the tactical news ticker marquee in pixels per second.",
            new AcceptableValueRange<float>(15f, 150f));
        MapIndustry = s.Toggle("MapIndustry", true,
            "On the expanded map, mark the factories (square), depots (diamond) and ammo dumps (triangle) your side knows of, in side colours. The MAP bezel's INDUSTRY layer switches it in game.");
        MapSupplyRoutes = s.Toggle("MapSupplyRoutes", false,
            "On the expanded map, a dashed line from each friendly factory, depot and ammo dump to the nearest point of the front, and a chevron on every known supply truck. The MAP bezel's SUPPLY ROUTES layer switches it in game.");
        MapTerrainOpacity = s.Entry("MapTerrainOpacity", 1.0f,
            "Alpha opacity of the satellite terrain map image.",
            new AcceptableValueRange<float>(0.10f, 1.0f));
        MapTrayOpacity = s.Entry("MapTrayOpacity", 0.15f,
            "Map darkening beneath terrain and symbols (0.0 = clear, 1.0 = dark solid).",
            new AcceptableValueRange<float>(0.0f, 1.0f));

        MapSymbology = s.ClientToggle("MapSymbology", true,
            "Draw expanded-map contacts as frameless solid symbols, one silhouette per platform class, tinted by side. Off keeps the game's bare icons.",
            MfdStrings.Settings.MapSymbols, "Contacts as solid symbols, one silhouette per platform class, tinted by side. OFF uses the game's icons.",
            SettingsTab.Map, "CONTACTS & MOUSE");
        // Keep the configuration key readable for existing profiles.
        MapMinis3D = s.Toggle("MapMinis3D", true, "Legacy relief miniature preference, retained for older profiles.");
        ExpandSelection = s.ClientToggle("ExpandSelection", true,
            "Hold the left mouse button still on the expanded map to grow a radius in metres. Release to add visible contacts. Drag or press Esc to cancel.",
            MfdStrings.Settings.ExpandSelection, "Hold left click still on the map to grow a circle. Release to add contacts. Drag or press Esc to cancel.",
            SettingsTab.Map, "CONTACTS & MOUSE");
        MapCursor = s.ClientToggle("MapCursor", true,
            "A themed cursor in missions. On the expanded map it shows what the mouse would do: select or drop a contact, box add or drop, pan, turn, place an armed tool, or move the selection. Off keeps the system arrow.",
            MfdStrings.Settings.TacticalCursor, "A themed cursor; on the map it shows what a click would do: select, drop, box, pan, turn, place or move. OFF uses the system arrow.",
            SettingsTab.Map, "CONTACTS & MOUSE");
        MapRightDragTurns = s.ClientToggle("MapRightDragTurns", true,
            "3D relief map: holding the right mouse button and dragging turns and tilts the view. A right click without movement opens the map menu either way.",
            MfdStrings.Settings.RightDragTurns, "Hold the right button and drag to turn and tilt the relief. A plain right click still opens the menu.",
            SettingsTab.Map, "CONTACTS & MOUSE", requires: reliefRow,
            gate: () => MapRelief3D.Value && MapTerrainImage.Value ? null : "Turn on 3D RELIEF first.");
        MapDoubleClickZoom = s.ClientToggle("MapDoubleClickZoom", true,
            "3D relief map: a double click on the ground centres and zooms in there.",
            MfdStrings.Settings.DoubleClickZoom, "On relief and flat map, a double click on empty ground centres and zooms in.",
            SettingsTab.Map, "CONTACTS & MOUSE");
        MapTurnSensitivity = s.ClientLevel("MapTurnSensitivity", 1f,
            "3D relief map: how fast a held-button drag turns and tilts the view.",
            0.25f, 4f, 0.25f, MfdStrings.Settings.TurnSpeed,
            "How fast a held-button drag turns and tilts the relief.",
            SettingsTab.Map, "CONTACTS & MOUSE", v => AvNum.Fixed(v, 2) + "x", reliefRow, "mouse",
            gate: () => MapRelief3D.Value && MapTerrainImage.Value ? null : "Turn on 3D RELIEF first.");
        MapZoomStep = s.ClientLevel("MapZoomStep", 1f,
            "3D relief map: how far one notch of the wheel zooms.",
            0.25f, 3f, 0.25f, MfdStrings.Settings.ZoomStep,
            "How far one notch of the mouse wheel zooms the relief.",
            SettingsTab.Map, "CONTACTS & MOUSE", v => AvNum.Fixed(v, 2) + "x", reliefRow, "mouse",
            gate: () => MapRelief3D.Value && MapTerrainImage.Value ? null : "Turn on 3D RELIEF first.");

        MapLeftDragBox = s.Toggle("MapLeftDragBox", false,
            "Expanded map: a plain left drag draws a selection box and Shift or Ctrl + drag pans. Off (default) is the other way round. The DRAG tool on the map corner switches it.");
        MapClickAdds = s.Toggle("MapClickAdds", true,
            "Expanded map: a click on a contact adds it to the selection, or drops it if already in. Off makes a click replace the selection; Shift or Ctrl + click still adds. The CLICK tool on the map corner switches it.");
        MapBoxSide = s.Entry("MapBoxSide", Domain.MapBoxSide.All,
            "Expanded map: which contacts a selection box picks up: All, Hostile or Friendly. The BOX tool on the map corner cycles it.");

        QuickMapSize = s.ClientLevel("QuickMapSize", 0.95f,
            "Height of the quick map as a share of screen height; it is wider than tall.",
            0.50f, 1.00f, 0.05f, MfdStrings.Settings.QuickMapSize,
            "Height of the quick map as a share of screen height; it is wider than tall.",
            SettingsTab.Map, "QUICK MAP", v => AvNum.Percent(v), ringGroup: "quick");
        QuickMapOpacity = s.ClientLevel("QuickMapOpacity", 0.58f,
            "How solid the quick map picture is; lower values show more of the world behind it.",
            0.20f, 0.90f, 0.05f, MfdStrings.Settings.QuickMapOpacity,
            "How solid the quick map picture is; lower values show more of the world behind it.",
            SettingsTab.Map, "QUICK MAP", v => AvNum.Percent(v), ringGroup: "quick");
        QuickMapNorthUp = s.ClientToggle("QuickMapNorthUp", true,
            "North stays up on the quick map; off turns it so your heading is up. N switches it and it is remembered.",
            MfdStrings.Settings.QuickMapNorthUp, "North stays up on the quick map. Off turns it so your heading is up. N switches it and it is remembered.",
            SettingsTab.Map, "QUICK MAP");
        QuickMapOverlays = s.ClientToggle("QuickMapOverlays", true,
            "Show airfields, front lines, the camera view and the cue to your landing zone, range mark or return field.",
            MfdStrings.Settings.QuickMapOverlays, "Show airfields, front lines, the camera view and the cue to your landing zone, range mark or return field.",
            SettingsTab.Map, "QUICK MAP");

        TerrainGhost = s.ClientLevel("TerrainGhost", 0f,
            "Draw terrain and shorelines in the visor palette. Ground near or above your altitude uses the caution color. Set to 0 to hide the grid. Requires a map with baked terrain.",
            0f, 1f, 0.05f, MfdStrings.Settings.TerrainGhost,
            "Trace terrain and coasts. High ground uses the caution color. Set to 0% to hide the grid.",
            SettingsTab.Hud, "TERRAIN", v => AvNum.Percent(v));

        // The quick map got much bigger: move players who never chose a size off the old default.
        ConfigEntry<int> quickMapDefaults = s.Entry("QuickMapDefaults", 0,
            "Internal marker, leave as it is: 1 once a config with the old quick map size has been given the new default.",
            new AcceptableValueRange<int>(0, 1));
        if (quickMapDefaults.Value < 1)
        {
            if (Mathf.Approximately(QuickMapSize.Value, .70f)) QuickMapSize.Value = .95f;
            quickMapDefaults.Value = 1;
        }

        ConfigEntry<int> quietDefaults = s.Entry("QuietVisorDefaults", 0,
            "Internal marker, leave as it is: 1 once a config saved before 0.2.5 has had TerrainGhost set back to its off default.",
            new AcceptableValueRange<int>(0, 1));
        if (quietDefaults.Value < 1)
        {
            TerrainGhost.Value = 0f;
            quietDefaults.Value = 1;
        }

        TargetPresetWheel = s.ClientToggle("TargetPresetWheel", true,
            "Offer the assigned TGT quick-slot presets as a page in the native cockpit radial menu.",
            MfdStrings.Settings.RadialPresets, "Show target preset slots in the cockpit radial menu.",
            SettingsTab.Hud, "COCKPIT MENU");
        TargetPresets = s.Entry("TargetPresets", "",
            "Saved TGT target-filter presets, stored by the PRESETS page. Internal format; do not hand-edit.");
        TargetPresetSlots = s.Entry("TargetPresetSlots", "||",
            "The three TGT quick-slot preset names, in order. Managed by the PRESETS page.");
        TargetPresetKey1 = s.Key("TargetPresetKey1", KeyCode.F6,
            "Apply TGT quick-slot 1 while flying. None disables the shortcut.",
            MfdStrings.Settings.TgtPreset1, "Applies TGT quick slot 1.", onPrompt: false);
        TargetPresetKey2 = s.Key("TargetPresetKey2", KeyCode.F9,
            "Apply TGT quick-slot 2 while flying. None disables the shortcut.",
            MfdStrings.Settings.TgtPreset2, "Applies TGT quick slot 2.", onPrompt: false);
        TargetPresetKey3 = s.Key("TargetPresetKey3", KeyCode.F10,
            "Apply TGT quick-slot 3 while flying. None disables the shortcut.",
            MfdStrings.Settings.TgtPreset3, "Applies TGT quick slot 3.", onPrompt: false);
        MapHoldKey = s.Key("MapHoldKey", KeyCode.V,
            "Quick map: tap to open or close it, hold to show it only while the key is down. Click selects, drag moves, the wheel zooms. None disables the key.",
            MfdStrings.Settings.MapHoldKey, "Tap to open or close the quick map. Hold to show it only while the key is down.", onPrompt: false);

        TargetWeaponOnly = s.Toggle("TargetWeaponOnly", false,
            "Show only targets suitable for the selected weapon in the TGT acquisition browser.");
        TargetRangeKm = s.Entry("TargetRangeKm", 0,
            "Maximum acquisition distance in kilometres: 0 (unlimited), 10, 25, 50, or 100.");
    }
}
