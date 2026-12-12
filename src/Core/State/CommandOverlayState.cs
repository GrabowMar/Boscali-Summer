using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

public static class SupportMapMode
{
    public static bool GestureArmed { get; internal set; }
    internal static event Action<bool, WarOpsFamily?> TabChanged;
    internal static void ShowTab(bool open, WarOpsFamily? family) => TabChanged?.Invoke(open, family);

    internal delegate bool OrbitReader(byte side, float time, out WarPoint start, out WarPoint end,
        out WarPoint overhead, out float footprint);
    internal static OrbitReader ReadOrbit;
    internal static Action<byte, SupportMapPlot> ReadPlot;
    // Borrow the full north-up colour raster. The command map owns its lifetime.
    internal static Func<UnityEngine.Texture2D> SatelliteImage;

    internal static void Clear() { TabChanged = null; ReadOrbit = null; ReadPlot = null; SatelliteImage = null; }
}

/// <summary>Caller-owned drawing data. The support module filters these markers for the observing side.</summary>
internal sealed class SupportMapPlot
{
    internal readonly List<WarPoint> Trucks = new(8);
    internal WarPoint? Home, Target;
    internal int ArmedSiteId;
    internal float ArmedRange;
    internal (WarPoint At, float Start, float End)? Launch;

    internal void Clear()
    {
        Trucks.Clear();
        Home = Target = null;
        ArmedSiteId = 0;
        ArmedRange = 0f;
        Launch = null;
    }
}

internal sealed class TacticalLogEntry
{
    public const string Air = "AIR", Ground = "GROUND", RadioTraffic = "RADIO", News = "NEWS";

    public static readonly string[] Categories = { Air, Ground, RadioTraffic, News };

    public readonly string Stamp, Category, Text;
    public readonly bool HasPlace;
    public readonly float X, Z;

    public TacticalLogEntry(string stamp, string category, string text, bool hasPlace, float x, float z)
    {
        Stamp = stamp ?? "";
        Category = category ?? News;
        Text = text ?? "";
        HasPlace = hasPlace;
        X = x;
        Z = z;
    }
}

internal static class CommandOverlayState
{
    public static event Action AppearanceChanged;
    public static event Action LayoutChanged;
    public static event Action TickerChanged;
    public static event Action GridOverlayChanged;
    public static event Action WarLayersChanged;

    public static void NotifyAppearanceChanged() => AppearanceChanged?.Invoke();
    public static void NotifyLayoutChanged() => LayoutChanged?.Invoke();
    public static void NotifyTickerChanged() => TickerChanged?.Invoke();
    public static void NotifyGridOverlayChanged() => GridOverlayChanged?.Invoke();

    public static bool WarLayerEnabled { get; private set; } = true;
    public static bool WarLayerFronts { get; private set; } = true;
    public static bool WarLayerOperation { get; private set; } = true;
    public static bool WarLayerSorties { get; private set; } = true;
    public static int SelectedFrontId { get; private set; }
    public static bool StrPlanning { get; set; }
    public static event Action<int> StrFrontPicked;
    internal static bool ProductionVisible { get; set; }
    internal static bool IndustryVisible { get; set; }
    internal static bool ResourcesVisible { get; set; } = true;
    internal static WarResource? ResourceFilter { get; set; }

    public static void SelectStrFront(int id)
    {
        if (StrPlanning && id > 0) StrFrontPicked?.Invoke(id);
    }

    public static void ShowResources(bool visible, WarResource? filter = null)
    {
        ResourcesVisible = visible;
        ResourceFilter = filter;
        WarLayersChanged?.Invoke();
    }

    public static void SetWarLayerEnabled(bool enabled)
    {
        if (WarLayerEnabled == enabled) return;
        WarLayerEnabled = enabled;
        WarLayersChanged?.Invoke();
    }

    public static void SetWarLayerFronts(bool enabled)
    {
        if (WarLayerFronts == enabled) return;
        WarLayerFronts = enabled;
        WarLayersChanged?.Invoke();
    }

    public static void SetWarLayerOperation(bool enabled)
    {
        if (WarLayerOperation == enabled) return;
        WarLayerOperation = enabled;
        WarLayersChanged?.Invoke();
    }

    public static void SetWarLayerSorties(bool enabled)
    {
        if (WarLayerSorties == enabled) return;
        WarLayerSorties = enabled;
        WarLayersChanged?.Invoke();
    }

    public static void SetSelectedFrontId(int frontId)
    {
        if (SelectedFrontId == frontId) return;
        SelectedFrontId = frontId;
        WarLayersChanged?.Invoke();
    }

    private static float terrainGhost;
    public static Func<float> GetTerrainGhost;
    public static Action<float> SetTerrainGhost;

    public static float TerrainGhost
    {
        get => GetTerrainGhost != null ? GetTerrainGhost() : terrainGhost;
        set
        {
            terrainGhost = value;
            SetTerrainGhost?.Invoke(value);
        }
    }

    internal static class MapProjection
    {
        public delegate bool ProjectHandler(float worldX, float worldZ, out float mapX, out float mapY);
        public delegate bool LandCheckHandler(out Func<float, float, bool> isLand);

        private static Func<bool> isActive;
        private static Func<int> revision;
        private static ProjectHandler project;
        private static Func<float, float, bool> focus;
        private static LandCheckHandler landCheck;

        public static bool IsActive => isActive != null && isActive();
        public static int Revision => revision != null ? revision() : 0;

        public static bool TryProject(float worldX, float worldZ, out float mapX, out float mapY)
        {
            if (project != null) return project(worldX, worldZ, out mapX, out mapY);
            mapX = mapY = 0f;
            return false;
        }

        public static bool TryWorldToCanvas(float worldX, float worldZ, out float mapX, out float mapY) =>
            TryProject(worldX, worldZ, out mapX, out mapY);

        public static bool Focus(float worldX, float worldZ) => focus != null && focus(worldX, worldZ);

        public static bool TryGetIsLand(out Func<float, float, bool> isLand)
        {
            if (landCheck != null) return landCheck(out isLand);
            isLand = null;
            return false;
        }

        public static void Bind(
            Func<bool> onIsActive,
            Func<int> onRevision,
            ProjectHandler onProject,
            Func<float, float, bool> onFocus,
            LandCheckHandler onLandCheck)
        {
            isActive = onIsActive;
            revision = onRevision;
            project = onProject;
            focus = onFocus;
            landCheck = onLandCheck;
        }

        public static void Unbind()
        {
            isActive = null;
            revision = null;
            project = null;
            focus = null;
            landCheck = null;
        }
    }

    internal static class TacticalLog
    {
        private static readonly TacticalLogEntry[] Empty = Array.Empty<TacticalLogEntry>();
        private static Action<string> radioHandler;
        private static Action<string, string> addHandler;
        private static Func<IReadOnlyList<TacticalLogEntry>> entriesReader;
        private static Func<int> revisionReader;

        public static event Action<string> GameLine;

        public static IReadOnlyList<TacticalLogEntry> Entries =>
            entriesReader != null ? entriesReader() ?? Empty : Empty;

        public static int Revision => revisionReader != null ? revisionReader() : 0;

        public static void Radio(string text) => radioHandler?.Invoke(text);

        public static void Add(string category, string text) => addHandler?.Invoke(category, text);

        public static void PublishGameLine(string text)
        {
            if (!string.IsNullOrEmpty(text)) GameLine?.Invoke(text);
        }

        public static void Bind(
            Action<string> onRadio,
            Action<string, string> onAdd,
            Func<IReadOnlyList<TacticalLogEntry>> onEntries,
            Func<int> onRevision)
        {
            radioHandler = onRadio;
            addHandler = onAdd;
            entriesReader = onEntries;
            revisionReader = onRevision;
        }

        public static void Unbind()
        {
            radioHandler = null;
            addHandler = null;
            entriesReader = null;
            revisionReader = null;
        }
    }

    public static void ResetForScene()
    {
        StrPlanning = ProductionVisible = IndustryVisible = false;
        ResourcesVisible = true;
        ResourceFilter = null;
        SupportMapMode.GestureArmed = false;
        WarLayerEnabled = true;
        WarLayerFronts = true;
        WarLayerOperation = true;
        WarLayerSorties = true;
        SelectedFrontId = 0;
    }

    public static void ClearBindings()
    {
        StrPlanning = ProductionVisible = IndustryVisible = false;
        ResourcesVisible = true;
        ResourceFilter = null;
        StrFrontPicked = null;
        SupportMapMode.Clear();
        AppearanceChanged = null;
        LayoutChanged = null;
        TickerChanged = null;
        GridOverlayChanged = null;
        WarLayersChanged = null;
        WarLayerEnabled = true;
        WarLayerFronts = true;
        WarLayerOperation = true;
        WarLayerSorties = true;
        SelectedFrontId = 0;
        GetTerrainGhost = null;
        SetTerrainGhost = null;
        MapProjection.Unbind();
        TacticalLog.Unbind();
    }
}
