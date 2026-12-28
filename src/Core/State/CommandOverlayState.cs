using System;
using System.Collections.Generic;

namespace BoscaliSummer.Core.State;

public enum StrMapTool : byte
{
    None = 0,
    Attack = 1,
    Defend = 2,
    AirPackage = 3,
    DeployGroup = 4,
    AssignGeneral = 5,
}

public readonly struct MapContextActionSpec
{
    public readonly string Label;
    public readonly string Subtitle;
    public readonly Action OnClick;
    public readonly bool Enabled;
    public readonly bool Accent;
    /// <summary>Actions with a section stand two abreast under its name.</summary>
    public readonly string Section;

    public MapContextActionSpec(string label, string subtitle, Action onClick, bool enabled = true, bool accent = false, string section = null)
    {
        Label = label ?? string.Empty;
        Subtitle = subtitle ?? string.Empty;
        OnClick = onClick;
        Enabled = enabled;
        Accent = accent;
        Section = section;
    }
}

internal readonly struct SupportSatSnapshot
{
    public readonly bool Alive;
    public readonly bool Burning;
    public readonly bool Dazzled;
    public readonly byte Tier;
    public readonly float X;
    public readonly float Z;
    public readonly float BurnFromX;
    public readonly float BurnFromZ;
    public readonly float StationX;
    public readonly float StationZ;
    public readonly float BurnProgress01;
    public readonly float BurnRemainingS;
    public readonly float BurnCooldownRemainingS;
    public readonly float FootprintM;
    public readonly float PassiveFootprintM;

    public SupportSatSnapshot(
        bool alive,
        bool burning,
        bool dazzled,
        byte tier,
        float x,
        float z,
        float burnFromX,
        float burnFromZ,
        float stationX,
        float stationZ,
        float burnProgress01,
        float burnRemainingS,
        float burnCooldownRemainingS,
        float footprintM,
        float passiveFootprintM)
    {
        Alive = alive;
        Burning = burning;
        Dazzled = dazzled;
        Tier = tier;
        X = x;
        Z = z;
        BurnFromX = burnFromX;
        BurnFromZ = burnFromZ;
        StationX = stationX;
        StationZ = stationZ;
        BurnProgress01 = burnProgress01;
        BurnRemainingS = burnRemainingS;
        BurnCooldownRemainingS = burnCooldownRemainingS;
        FootprintM = footprintM;
        PassiveFootprintM = passiveFootprintM;
    }
}

public static class SupportMapMode
{
    public static bool GestureArmed { get; internal set; }
    internal static event Action<bool, WarOpsFamily?> TabChanged;
    internal static void ShowTab(bool open, WarOpsFamily? family) => TabChanged?.Invoke(open, family);

    internal delegate bool SatelliteReader(byte side, float time, out SupportSatSnapshot sat);
    internal static SatelliteReader ReadSatellite;
    internal static Action<byte, SupportMapPlot> ReadPlot;
    /// <summary>What the armed call finds at a spot, null when there is nothing to say; blind when its guns see no target there.</summary>
    internal delegate string AimReader(float x, float z, out bool blind);
    internal static AimReader ReadAim;
    // Borrow the full north-up colour raster. The command map owns its lifetime.
    internal static Func<UnityEngine.Texture2D> SatelliteImage;

    internal static void Clear() { GestureArmed = false; TabChanged = null; ReadSatellite = null; ReadPlot = null; ReadAim = null; SatelliteImage = null; }
}

/// <summary>Caller-owned drawing data. The support module filters these markers for the observing side.</summary>
internal sealed class SupportMapPlot
{
    internal readonly List<WarPoint> Trucks = new(8);
    internal WarPoint? Home, Target;
    internal int ArmedSiteId;
    internal float ArmedRange;
    internal float GunReach;
    internal (WarPoint At, float Start, float End)? Launch;
    /// <summary>The own SOF team waiting in the field, and how far from there it takes the next call.</summary>
    internal (WarPoint At, float Until, float Reach)? Team;

    internal void Clear()
    {
        Trucks.Clear();
        Home = Target = null;
        ArmedSiteId = 0;
        ArmedRange = GunReach = 0f;
        Launch = null;
        Team = null;
    }
}

internal sealed class TacticalLogEntry
{
    public const string Air = "AIR", Ground = "GROUND", RadioTraffic = "RADIO", News = "NEWS";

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
    public static bool CommanderMode { get; private set; }
    public static bool IsCommanderActive => CommanderMode;
    public static StrMapTool ActiveStrTool { get; private set; }
    public static int PendingGeneralId { get; private set; }
    public static WarAirPackageKind PendingAirPackageKind { get; private set; }
    public static WarGroupTemplate PendingGroupTemplate { get; private set; }
    public static bool PendingGroupEmergencyBuy { get; private set; }
    public static bool ClusterUnitIcons { get; private set; } = true;
    public static int SelectedAirPackageId { get; private set; }
    public static event Action<int> StrFrontPicked;
    internal static bool ProductionVisible { get; set; }
    internal static bool IndustryVisible { get; set; }
    internal static bool ResourcesVisible { get; set; } = true;
    internal static WarResource? ResourceFilter { get; set; }
    public static bool AvionicsTakeControlVisible { get; set; }

    private static readonly List<int> selectedGroupIds = new List<int>(16);
    public static IReadOnlyList<int> SelectedGroupIds => selectedGroupIds;
    public static int PrimarySelectedGroupId => selectedGroupIds.Count > 0 ? selectedGroupIds[0] : 0;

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
        bool toolCleared = !active && (ActiveStrTool != StrMapTool.None || PendingGeneralId != 0 || SelectedAirPackageId != 0 || selectedGroupIds.Count > 0);
        if (CommanderMode == active && !toolCleared) return;
        CommanderMode = active;
        if (!active)
        {
            ActiveStrTool = StrMapTool.None;
            PendingGeneralId = 0;
            PendingGroupEmergencyBuy = false;
            SelectedAirPackageId = 0;
            selectedGroupIds.Clear();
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

    public static void SetPendingAirPackageKind(WarAirPackageKind kind)
    {
        if (PendingAirPackageKind == kind) return;
        PendingAirPackageKind = kind;
        CommanderModeChanged?.Invoke();
    }

    public static void SetPendingGroupDeploy(WarGroupTemplate template, bool emergencyBuy)
    {
        if (PendingGroupTemplate == template && PendingGroupEmergencyBuy == emergencyBuy) return;
        PendingGroupTemplate = template;
        PendingGroupEmergencyBuy = emergencyBuy;
        CommanderModeChanged?.Invoke();
    }

    public static void SetSelectedAirPackage(int packageId)
    {
        if (SelectedAirPackageId == packageId) return;
        SelectedAirPackageId = packageId > 0 ? packageId : 0;
        StrSelectionChanged?.Invoke();
        WarLayersChanged?.Invoke();
    }

    public static bool IsGroupSelected(int groupId)
    {
        if (groupId <= 0) return false;
        for (int i = 0; i < selectedGroupIds.Count; i++)
            if (selectedGroupIds[i] == groupId) return true;
        return false;
    }

    public static void SetSelectedGroup(int groupId)
    {
        if (groupId <= 0)
        {
            ClearSelectedGroups();
            return;
        }
        if (selectedGroupIds.Count == 1 && selectedGroupIds[0] == groupId) return;
        selectedGroupIds.Clear();
        selectedGroupIds.Add(groupId);
        SelectedAirPackageId = 0;
        StrSelectionChanged?.Invoke();
        WarLayersChanged?.Invoke();
    }

    public static void SetSelectedGroups(IReadOnlyList<int> groupIds)
    {
        if (groupIds == null || groupIds.Count == 0)
        {
            ClearSelectedGroups();
            return;
        }

        bool same = true;
        int validCount = 0;
        for (int i = 0; i < groupIds.Count; i++)
        {
            int id = groupIds[i];
            if (id <= 0) continue;
            bool dup = false;
            for (int j = 0; j < i; j++)
            {
                if (groupIds[j] == id) { dup = true; break; }
            }
            if (dup) continue;
            if (validCount >= selectedGroupIds.Count || selectedGroupIds[validCount] != id) same = false;
            validCount++;
        }
        if (same && validCount == selectedGroupIds.Count) return;

        selectedGroupIds.Clear();
        for (int i = 0; i < groupIds.Count; i++)
        {
            int id = groupIds[i];
            if (id <= 0 || IsGroupSelected(id)) continue;
            selectedGroupIds.Add(id);
        }
        SelectedAirPackageId = 0;
        StrSelectionChanged?.Invoke();
        WarLayersChanged?.Invoke();
    }

    public static void ToggleSelectedGroup(int groupId)
    {
        if (groupId <= 0) return;
        for (int i = 0; i < selectedGroupIds.Count; i++)
        {
            if (selectedGroupIds[i] == groupId)
            {
                selectedGroupIds.RemoveAt(i);
                StrSelectionChanged?.Invoke();
                WarLayersChanged?.Invoke();
                return;
            }
        }
        selectedGroupIds.Add(groupId);
        SelectedAirPackageId = 0;
        StrSelectionChanged?.Invoke();
        WarLayersChanged?.Invoke();
    }

    public static void ClearSelectedGroups()
    {
        if (selectedGroupIds.Count == 0) return;
        selectedGroupIds.Clear();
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

    internal static readonly StateSlot<IMapProjectionPort> MapProjectionSlot = new StateSlot<IMapProjectionPort>("CommandOverlay.MapProjection");
    internal static readonly StateSlot<ITacticalLogPort> TacticalLogSlot = new StateSlot<ITacticalLogPort>("CommandOverlay.TacticalLog");

    internal static class MapProjection
    {
        public delegate bool ProjectHandler(float worldX, float worldZ, out float mapX, out float mapY);
        public delegate bool LandCheckHandler(out Func<float, float, bool> isLand);

        private static UnityEngine.RectTransform theaterVectorHost;
        private static UnityEngine.RectTransform interactiveChromeHost;

        public static bool IsActive { get { IMapProjectionPort p = MapProjectionSlot.Current; return p != null && p.IsActive; } }
        public static int Revision { get { IMapProjectionPort p = MapProjectionSlot.Current; return p != null ? p.Revision : 0; } }
        public static int HostsRevision { get; private set; }
        /// <summary>Active 3D Relief lens mode (0=Tactical, 1=Logistics, 2=Ops, ...).</summary>
        public static byte ReliefMode { get; set; }
        public static UnityEngine.RectTransform TheaterVectorHost => theaterVectorHost != null ? theaterVectorHost : null;

        public static void BindHosts(UnityEngine.RectTransform vectorHost, UnityEngine.RectTransform chromeHost)
        {
            if (ReferenceEquals(theaterVectorHost, vectorHost) && ReferenceEquals(interactiveChromeHost, chromeHost)) return;
            theaterVectorHost = vectorHost;
            interactiveChromeHost = chromeHost;
            HostsRevision++;
        }

        public static void ClearHosts()
        {
            ReliefMode = 0;
            if (ReferenceEquals(theaterVectorHost, null) && ReferenceEquals(interactiveChromeHost, null)) return;
            theaterVectorHost = null;
            interactiveChromeHost = null;
            HostsRevision++;
        }

        public static bool TryProject(float worldX, float worldZ, out float mapX, out float mapY)
        {
            IMapProjectionPort p = MapProjectionSlot.Current;
            if (p != null) return p.TryProject(worldX, worldZ, out mapX, out mapY);
            mapX = mapY = 0f;
            return false;
        }

        public static bool Focus(float worldX, float worldZ)
        {
            IMapProjectionPort p = MapProjectionSlot.Current;
            return p != null && p.Focus(worldX, worldZ);
        }

        public static bool TryGetIsLand(out Func<float, float, bool> isLand)
        {
            IMapProjectionPort p = MapProjectionSlot.Current;
            if (p != null) return p.TryGetIsLand(out isLand);
            isLand = null;
            return false;
        }

        public static void Bind(IMapProjectionPort port) => MapProjectionSlot.Bind(port);

        public static void Unbind()
        {
            MapProjectionSlot.Unbind();
            ClearHosts();
        }
    }

    internal static class TacticalLog
    {
        private static readonly TacticalLogEntry[] Empty = Array.Empty<TacticalLogEntry>();

        public static event Action<string> GameLine;

        public static IReadOnlyList<TacticalLogEntry> Entries
        {
            get { ITacticalLogPort p = TacticalLogSlot.Current; return p != null ? p.Entries ?? Empty : Empty; }
        }

        public static void Radio(string text) { ITacticalLogPort p = TacticalLogSlot.Current; if (p != null) p.Radio(text); }

        public static void PublishGameLine(string text)
        {
            if (!string.IsNullOrEmpty(text)) GameLine?.Invoke(text);
        }

        public static void Bind(ITacticalLogPort port) => TacticalLogSlot.Bind(port);

        public static void Unbind() => TacticalLogSlot.Unbind();
    }

    /// <summary>The front lines exactly as the war map draws them, for whatever has to point at a drawn line.</summary>
    public static IReadOnlyList<WarFrontLineView> DrawnFronts { get; private set; } = Array.Empty<WarFrontLineView>();
    public static int DrawnFrontsRevision { get; private set; }

    public static void PublishFronts(IReadOnlyList<WarFrontLineView> lines)
    {
        DrawnFronts = lines;
        DrawnFrontsRevision++;
    }

    /// <summary>Where a front's tag and clicks belong: on its drawn line, next to the road it fights over.</summary>
    public static bool TryFrontAnchor(in WarSnapshotView snapshot, in WarFrontView front, out float x, out float z)
    {
        x = z = 0f;
        if (front.IsPlayerDrawn && front.ControlPoints != null && front.ControlPoints.Length > 0)
        {
            WarPoint middle = front.ControlPoints[front.ControlPoints.Length / 2];
            (x, z) = (middle.X, middle.Z);
            return true;
        }
        for (int i = 0; i < snapshot.FrontLines.Count; i++)
        {
            WarFrontLineView line = snapshot.FrontLines[i];
            if (line.ComponentId != front.ComponentId || line.Points.Length == 0) continue;
            WarPoint middle = line.Points[line.Points.Length / 2];
            (x, z) = (middle.X, middle.Z);
            float nearest = float.PositiveInfinity;
            for (int d = 0; d < DrawnFronts.Count; d++)
            {
                if (DrawnFronts[d].ComponentId != front.ComponentId) continue;
                foreach (WarPoint p in DrawnFronts[d].Points)
                {
                    float dx = p.X - middle.X, dz = p.Z - middle.Z, distance = dx * dx + dz * dz;
                    if (distance < nearest) (nearest, x, z) = (distance, p.X, p.Z);
                }
            }
            return true;
        }
        if (front.HqZoneId <= 0 || !WarMapRoute.TryZone(in snapshot, front.HqZoneId, out WarZoneView hq)) return false;
        (x, z) = (hq.X, hq.Z);
        return true;
    }

    public static void ResetForScene()
    {
        PublishFronts(Array.Empty<WarFrontLineView>());
        CommanderMode = ProductionVisible = IndustryVisible = AvionicsTakeControlVisible = false;
        ActiveStrTool = StrMapTool.None;
        PendingGeneralId = 0;
        PendingAirPackageKind = WarAirPackageKind.CapSweep;
        PendingGroupTemplate = WarGroupTemplate.Armor;
        PendingGroupEmergencyBuy = false;
        ClusterUnitIcons = true;
        SelectedAirPackageId = 0;
        selectedGroupIds.Clear();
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
        CommanderMode = ProductionVisible = IndustryVisible = AvionicsTakeControlVisible = false;
        ActiveStrTool = StrMapTool.None;
        PendingGeneralId = 0;
        PendingAirPackageKind = WarAirPackageKind.CapSweep;
        PendingGroupTemplate = WarGroupTemplate.Armor;
        PendingGroupEmergencyBuy = false;
        ClusterUnitIcons = true;
        SelectedAirPackageId = 0;
        selectedGroupIds.Clear();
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
