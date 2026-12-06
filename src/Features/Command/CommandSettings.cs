using BepInEx.Configuration;
using UnityEngine;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Command.Domain;

namespace BoscaliSummer.Features.Command;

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

    internal static void Bind(ModuleContext ctx, CommandSettings settings)
    {
        Current = settings;
        ctx.OnTeardown(() =>
        {
            if (ReferenceEquals(Current, settings)) Current = null;
        });
    }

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
            "STR layer on the expanded map: the main effort's ring, axis and ground groups, and the reinforcement route once a wave desk reports a depot (none does in this build). The layer plate's OPERATION switch changes it in game.");
        StrOverlaySorties = s.Toggle("StrOverlaySorties", true,
            "STR layer on the expanded map: the sorties tied to the operation, and enemy command posts (this build ties no sortie and reports no post yet). The layer plate's SORTIES switch changes it in game.");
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
            0.2f, 2.0f, 0.1f, "SECTOR REFRESH",
            "How often the map's sector grid updates. Longer intervals reduce CPU work. Default: 0.75 s.",
            SettingsTab.Performance, "MAP GRID", v => AvNum.Seconds(v, 1));

        MapTerrainImage = s.ClientToggle("MapTerrainImage", true,
            "Display satellite terrain map image under tactical overlays.",
            "TERRAIN IMAGE", "Show the satellite terrain beneath map symbols.",
            out ClientSettingToggle terrainRow, SettingsTab.Map, "MAP CONSOLE");
        MapRelief3D = s.ClientToggle("MapRelief3D", true,
            "Show a tilted tactical model from baked game terrain when the expanded map is open. The native map remains available when terrain data is missing or this is off.",
            "3D RELIEF", "Render baked game terrain as a tilted tactical model. Symbols, front line and clicks follow the same surface.",
            out ClientSettingToggle reliefRow, SettingsTab.Map, "MAP CONSOLE", requires: terrainRow,
            gate: () => MapTerrainImage.Value ? null : "Turn on terrain image first.");
        NewsTickerEnabled = s.ClientToggle("NewsTicker", true,
            "Display the scrolling frontline news and theater dispatch marquee above the tactical map.",
            "NEWS TICKER", "Show theater dispatches above the map.",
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
            "MAP SYMBOLS", "Contacts as solid symbols, one silhouette per platform class, tinted by side. OFF: the game's icons.",
            out ClientSettingToggle symbolsRow, SettingsTab.Map, "CONTACTS & MOUSE");
        MapMinis3D = s.ClientToggle("MapMinis3D", true,
            "On the 3D relief map, stand a small low-poly model on the terrain for each contact instead of its flat symbol. All of them are one mesh and one draw call. Needs MapSymbology and MapRelief3D; the flat map always uses symbols.",
            "3D MINIATURES", "A small low-poly model stands on the relief for each contact instead of its flat symbol.",
            SettingsTab.Map, "CONTACTS & MOUSE", requires: reliefRow,
            gate: () => !MapRelief3D.Value || !MapTerrainImage.Value ? "Turn on 3D RELIEF first." : !symbolsRow.Value ? "Turn on MAP SYMBOLS first." : null);
        MapCursor = s.ClientToggle("MapCursor", true,
            "A themed cursor in missions. On the expanded map it shows what the mouse would do: select or drop a contact, box add or drop, pan, turn, place an armed tool, or move the selection. Off keeps the system arrow.",
            "TACTICAL CURSOR", "A themed cursor; on the map it shows what a click would do: select, drop, box, pan, turn, place or move. OFF: the system arrow.",
            SettingsTab.Map, "CONTACTS & MOUSE");
        MapRightDragTurns = s.ClientToggle("MapRightDragTurns", true,
            "3D relief map: holding the right mouse button and dragging turns and tilts the view. A right click without movement opens the map menu either way.",
            "RIGHT-DRAG TURNS", "Hold the right button and drag to turn and tilt the relief. A plain right click still opens the menu.",
            SettingsTab.Map, "CONTACTS & MOUSE", requires: reliefRow,
            gate: () => MapRelief3D.Value && MapTerrainImage.Value ? null : "Turn on 3D RELIEF first.");
        MapDoubleClickZoom = s.ClientToggle("MapDoubleClickZoom", true,
            "3D relief map: a double click on the ground centres and zooms in there.",
            "DOUBLE-CLICK ZOOM", "A double click on empty ground centres and zooms in there (relief and flat map).",
            SettingsTab.Map, "CONTACTS & MOUSE");
        MapTurnSensitivity = s.ClientLevel("MapTurnSensitivity", 1f,
            "3D relief map: how fast a held-button drag turns and tilts the view.",
            0.25f, 4f, 0.25f, "TURN SPEED",
            "How fast a held-button drag turns and tilts the relief.",
            SettingsTab.Map, "CONTACTS & MOUSE", v => AvNum.Fixed(v, 2) + "x", reliefRow, "mouse",
            gate: () => MapRelief3D.Value && MapTerrainImage.Value ? null : "Turn on 3D RELIEF first.");
        MapZoomStep = s.ClientLevel("MapZoomStep", 1f,
            "3D relief map: how far one notch of the wheel zooms.",
            0.25f, 3f, 0.25f, "ZOOM STEP",
            "How far one notch of the mouse wheel zooms the relief.",
            SettingsTab.Map, "CONTACTS & MOUSE", v => AvNum.Fixed(v, 2) + "x", reliefRow, "mouse",
            gate: () => MapRelief3D.Value && MapTerrainImage.Value ? null : "Turn on 3D RELIEF first.");

        MapLeftDragBox = s.Toggle("MapLeftDragBox", false,
            "Expanded map: a plain left drag draws a selection box and Shift or Ctrl + drag pans. Off (default) is the other way round. The DRAG tool on the map corner switches it.");
        MapClickAdds = s.Toggle("MapClickAdds", true,
            "Expanded map: a click on a contact adds it to the selection (or drops it if already in). Off makes a click replace the selection; Shift or Ctrl + click still adds. The CLICK tool on the map corner switches it.");
        MapBoxSide = s.Entry("MapBoxSide", Domain.MapBoxSide.All,
            "Expanded map: which contacts a selection box picks up - All, Hostile or Friendly. The BOX tool on the map corner cycles it.");

        QuickMapSize = s.ClientLevel("QuickMapSize", 0.70f,
            "Quick map size as a share of screen height while holding MapHoldKey.",
            0.50f, 0.90f, 0.04f, "QUICK MAP SIZE",
            "Quick map size as a share of screen height while holding MAP HOLD KEY.",
            SettingsTab.Map, "QUICK MAP", v => AvNum.Percent(v), ringGroup: "quick");
        QuickMapOpacity = s.ClientLevel("QuickMapOpacity", 0.58f,
            "Terrain and backdrop readability of the quick map while held.",
            0.20f, 0.90f, 0.05f, "QUICK MAP OPACITY",
            "Terrain and backdrop readability of the quick map while held.",
            SettingsTab.Map, "QUICK MAP", v => AvNum.Percent(v), ringGroup: "quick");
        QuickMapNorthUp = s.ClientToggle("QuickMapNorthUp", false,
            "Start quick map North-Up instead of Heading-Up (can also toggle with N while held).",
            "QUICK MAP NORTH-UP", "Start quick map North-Up instead of Heading-Up (can also toggle with N while held).",
            SettingsTab.Map, "QUICK MAP");
        QuickMapOverlays = s.ClientToggle("QuickMapOverlays", true,
            "Show airbases and the tactical frontline/control overlay on the quick map.",
            "QUICK MAP OVERLAYS", "Show airbases and the tactical frontline/control overlay on the quick map.",
            SettingsTab.Map, "QUICK MAP");

        TerrainGhost = s.ClientLevel("TerrainGhost", 0f,
            "Visor terrain ghost: a very faint wire relief of the real ground around and below your aircraft, drawn over the cockpit view in the HUD's green. Ground that can hit you glows brighter in the same green. 0 turns it off, 1 is clearly visible. Needs a map with baked terrain. Applies now; no restart.",
            0f, 1f, 0.05f, "TERRAIN GHOST",
            "Show a faint wireframe of nearby terrain. Set to 0% to hide it.",
            SettingsTab.Hud, "TERRAIN", v => AvNum.Percent(v));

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
            "RADIAL PRESETS", "Show target preset slots in the cockpit radial menu.",
            SettingsTab.Hud, "COCKPIT MENU");
        TargetPresets = s.Entry("TargetPresets", "",
            "Saved TGT target-filter presets, stored by the PRESETS page. Internal format; do not hand-edit.");
        TargetPresetSlots = s.Entry("TargetPresetSlots", "||",
            "The three TGT quick-slot preset names, in order. Managed by the PRESETS page.");
        TargetPresetKey1 = s.Key("TargetPresetKey1", KeyCode.F6,
            "Apply TGT quick-slot 1 while flying. None disables the shortcut.",
            "TGT PRESET 1", "Applies TGT quick slot 1.", onPrompt: false);
        TargetPresetKey2 = s.Key("TargetPresetKey2", KeyCode.F9,
            "Apply TGT quick-slot 2 while flying. None disables the shortcut.",
            "TGT PRESET 2", "Applies TGT quick slot 2.", onPrompt: false);
        TargetPresetKey3 = s.Key("TargetPresetKey3", KeyCode.F10,
            "Apply TGT quick-slot 3 while flying. None disables the shortcut.",
            "TGT PRESET 3", "Applies TGT quick slot 3.", onPrompt: false);
        MapHoldKey = s.Key("MapHoldKey", KeyCode.V,
            "Hold while flying to enlarge a translucent tactical quick map over the cockpit (scroll or +/- to zoom, N to toggle North-Up). None disables the key.",
            "MAP HOLD KEY", "Hold to enlarge the tactical quick map in flight (scroll/+/- zoom, N north-up).", onPrompt: false);

        TargetWeaponOnly = s.Toggle("TargetWeaponOnly", false,
            "Show only targets suitable for the selected weapon in the TGT acquisition browser.");
        TargetRangeKm = s.Entry("TargetRangeKm", 0,
            "Maximum acquisition distance in kilometres: 0 (unlimited), 10, 25, 50, or 100.");
    }
}
