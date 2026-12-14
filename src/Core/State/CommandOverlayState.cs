using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

public enum StrMapTool : byte
{
    None = 0,
    DrawFront = 1,
    DrawFallback = 2,
    DrawOffensive = 3,
    AssignBrigade = 4,
    PlaceGarrison = 5,
    PlacePatrol = 6,
    AssignGeneral = 7,
}

public readonly struct MapContextActionSpec
{
    public readonly string Label;
    public readonly string Subtitle;
    public readonly Action OnClick;
    public readonly bool Enabled;
    public readonly bool Accent;

    public MapContextActionSpec(string label, string subtitle, Action onClick, bool enabled = true, bool accent = false)
    {
        Label = label ?? string.Empty;
        Subtitle = subtitle ?? string.Empty;
        OnClick = onClick;
        Enabled = enabled;
        Accent = accent;
    }
}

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
    public static event Action CommanderModeChanged;
    public static event Action StrSelectionChanged;
    public static event Action<float, float, byte> OrderPingRequested;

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
    public static bool CommanderMode { get; private set; }
    public static bool IsCommanderActive => CommanderMode || StrPlanning;
    public static StrMapTool ActiveStrTool { get; private set; }
    public static int PendingGeneralId { get; private set; }
    public static int PendingTemplateId { get; private set; }
    public static event Action<int> StrFrontPicked;
    internal static bool ProductionVisible { get; set; }
    internal static bool IndustryVisible { get; set; }
    internal static bool ResourcesVisible { get; set; } = true;
    internal static WarResource? ResourceFilter { get; set; }

    private static readonly List<int> selectedBrigadeIds = new List<int>(16);
    public static IReadOnlyList<int> SelectedBrigadeIds => selectedBrigadeIds;
    public static int PrimarySelectedBrigadeId => selectedBrigadeIds.Count > 0 ? selectedBrigadeIds[0] : 0;

    private sealed class ContextContributorEntry
    {
        public string Key;
        public Action<float, float, int, int, List<MapContextActionSpec>> Callback;
    }

    private static readonly List<ContextContributorEntry> contextContributors = new List<ContextContributorEntry>(8);

    public static void SelectStrFront(int id)
    {
        if (IsCommanderActive && id > 0) StrFrontPicked?.Invoke(id);
    }

    public static void SetCommanderMode(bool active)
    {
        bool toolCleared = !active && (ActiveStrTool != StrMapTool.None || PendingGeneralId != 0 || PendingTemplateId != 0);
        if (CommanderMode == active && !toolCleared) return;
        CommanderMode = active;
        if (!active)
        {
            ActiveStrTool = StrMapTool.None;
            PendingGeneralId = 0;
            PendingTemplateId = 0;
        }
        CommanderModeChanged?.Invoke();
        WarLayersChanged?.Invoke();
    }

    public static void SetActiveStrTool(StrMapTool tool)
    {
        if (ActiveStrTool == tool) return;
        ActiveStrTool = tool;
        CommanderModeChanged?.Invoke();
        WarLayersChanged?.Invoke();
    }

    public static void SetPendingGeneralId(int generalId)
    {
        if (PendingGeneralId == generalId) return;
        PendingGeneralId = generalId;
        CommanderModeChanged?.Invoke();
    }

    public static void SetPendingTemplateId(int templateId)
    {
        if (PendingTemplateId == templateId) return;
        PendingTemplateId = templateId;
        CommanderModeChanged?.Invoke();
    }

    public static bool IsBrigadeSelected(int brigadeId)
    {
        if (brigadeId <= 0) return false;
        for (int i = 0; i < selectedBrigadeIds.Count; i++)
            if (selectedBrigadeIds[i] == brigadeId) return true;
        return false;
    }

    public static void SetSelectedBrigade(int brigadeId)
    {
        if (brigadeId <= 0)
        {
            ClearSelectedBrigades();
            return;
        }
        if (selectedBrigadeIds.Count == 1 && selectedBrigadeIds[0] == brigadeId) return;
        selectedBrigadeIds.Clear();
        selectedBrigadeIds.Add(brigadeId);
        StrSelectionChanged?.Invoke();
        WarLayersChanged?.Invoke();
    }

    public static void SetSelectedBrigades(IReadOnlyList<int> brigadeIds)
    {
        if (brigadeIds == null || brigadeIds.Count == 0)
        {
            ClearSelectedBrigades();
            return;
        }

        bool same = true;
        int validCount = 0;
        for (int i = 0; i < brigadeIds.Count; i++)
        {
            int id = brigadeIds[i];
            if (id <= 0) continue;
            bool dup = false;
            for (int j = 0; j < i; j++)
            {
                if (brigadeIds[j] == id) { dup = true; break; }
            }
            if (dup) continue;
            if (validCount >= selectedBrigadeIds.Count || selectedBrigadeIds[validCount] != id) same = false;
            validCount++;
        }
        if (same && validCount == selectedBrigadeIds.Count) return;

        selectedBrigadeIds.Clear();
        for (int i = 0; i < brigadeIds.Count; i++)
        {
            int id = brigadeIds[i];
            if (id <= 0 || IsBrigadeSelected(id)) continue;
            selectedBrigadeIds.Add(id);
        }
        StrSelectionChanged?.Invoke();
        WarLayersChanged?.Invoke();
    }

    public static void ToggleSelectedBrigade(int brigadeId)
    {
        if (brigadeId <= 0) return;
        for (int i = 0; i < selectedBrigadeIds.Count; i++)
        {
            if (selectedBrigadeIds[i] == brigadeId)
            {
                selectedBrigadeIds.RemoveAt(i);
                StrSelectionChanged?.Invoke();
                WarLayersChanged?.Invoke();
                return;
            }
        }
        selectedBrigadeIds.Add(brigadeId);
        StrSelectionChanged?.Invoke();
        WarLayersChanged?.Invoke();
    }

    public static void ClearSelectedBrigades()
    {
        if (selectedBrigadeIds.Count == 0) return;
        selectedBrigadeIds.Clear();
        StrSelectionChanged?.Invoke();
        WarLayersChanged?.Invoke();
    }

    public static void RegisterContextContributor(
        string key,
        Action<float, float, int, int, List<MapContextActionSpec>> contributor)
    {
        if (string.IsNullOrEmpty(key)) return;
        if (contributor == null)
        {
            UnregisterContextContributor(key);
            return;
        }
        for (int i = 0; i < contextContributors.Count; i++)
        {
            if (string.Equals(contextContributors[i].Key, key, StringComparison.Ordinal))
            {
                contextContributors[i].Callback = contributor;
                return;
            }
        }
        contextContributors.Add(new ContextContributorEntry { Key = key, Callback = contributor });
    }

    public static void UnregisterContextContributor(string key)
    {
        if (string.IsNullOrEmpty(key)) return;
        for (int i = contextContributors.Count - 1; i >= 0; i--)
        {
            if (string.Equals(contextContributors[i].Key, key, StringComparison.Ordinal))
            {
                contextContributors.RemoveAt(i);
                return;
            }
        }
    }

    public static void CollectContextActions(
        float worldX,
        float worldZ,
        int frontId,
        int brigadeId,
        List<MapContextActionSpec> output)
    {
        if (output == null) return;
        for (int i = 0; i < contextContributors.Count; i++)
        {
            ContextContributorEntry entry = contextContributors[i];
            if (entry.Callback == null) continue;
            try
            {
                entry.Callback(worldX, worldZ, frontId, brigadeId, output);
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("CommandOverlayState.ContextContributor:" + entry.Key, ex);
            }
        }
    }

    public static void EmitOrderPing(float worldX, float worldZ, byte kind = 0) =>
        OrderPingRequested?.Invoke(worldX, worldZ, kind);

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
        StrSelectionChanged?.Invoke();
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
        private static UnityEngine.RectTransform theaterVectorHost;
        private static UnityEngine.RectTransform interactiveChromeHost;

        public static bool IsActive => isActive != null && isActive();
        public static int Revision => revision != null ? revision() : 0;
        public static int HostsRevision { get; private set; }
        public static UnityEngine.RectTransform TheaterVectorHost => theaterVectorHost != null ? theaterVectorHost : null;
        public static UnityEngine.RectTransform InteractiveChromeHost => interactiveChromeHost != null ? interactiveChromeHost : null;

        public static void BindHosts(UnityEngine.RectTransform vectorHost, UnityEngine.RectTransform chromeHost)
        {
            if (ReferenceEquals(theaterVectorHost, vectorHost) && ReferenceEquals(interactiveChromeHost, chromeHost)) return;
            theaterVectorHost = vectorHost;
            interactiveChromeHost = chromeHost;
            HostsRevision++;
        }

        public static void ClearHosts()
        {
            if (ReferenceEquals(theaterVectorHost, null) && ReferenceEquals(interactiveChromeHost, null)) return;
            theaterVectorHost = null;
            interactiveChromeHost = null;
            HostsRevision++;
        }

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
            ClearHosts();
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
        StrPlanning = CommanderMode = ProductionVisible = IndustryVisible = false;
        ActiveStrTool = StrMapTool.None;
        PendingGeneralId = 0;
        PendingTemplateId = 0;
        selectedBrigadeIds.Clear();
        ResourcesVisible = true;
        ResourceFilter = null;
        SupportMapMode.GestureArmed = false;
        WarLayerEnabled = true;
        WarLayerFronts = true;
        WarLayerOperation = true;
        WarLayerSorties = true;
        SelectedFrontId = 0;
        MapProjection.ClearHosts();
    }

    public static void ClearBindings()
    {
        StrPlanning = CommanderMode = ProductionVisible = IndustryVisible = false;
        ActiveStrTool = StrMapTool.None;
        PendingGeneralId = 0;
        PendingTemplateId = 0;
        selectedBrigadeIds.Clear();
        ResourcesVisible = true;
        ResourceFilter = null;
        StrFrontPicked = null;
        CommanderModeChanged = null;
        StrSelectionChanged = null;
        OrderPingRequested = null;
        contextContributors.Clear();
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
