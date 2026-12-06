using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Hud.Domain.Scope;

namespace BoscaliSummer.Features.Cockpit.Hud.Domain;

internal enum ScopePage : byte { Threat, Shot, MissileCam, Approach, Wing, Strike, Dock, Objective, Systems, Cargo }

internal static class CuePriority
{
    public const int PageCount = 10;
    public static ushort Bit(ScopePage page) => (ushort)(1 << (int)page);
    public static bool Has(ushort mask, ScopePage page) => (mask & Bit(page)) != 0;
}

internal static class NativeTakeover
{
    public static bool Hide(bool boardAlive, bool painted, bool hudUp, bool batchMode, bool elementDrawn) =>
        boardAlive && painted && hudUp && !batchMode && elementDrawn;

    public const float StaleSeconds = 0.5f;

    public static bool Stale(float now, float presentedAt) => now - presentedAt > StaleSeconds;
}

internal struct DiscoveryGate
{
    private int aircraft, manager;
    private bool done;

    public bool Needs(int aircraftId, int managerId)
    {
        if (aircraftId != 0 && aircraftId != aircraft) { aircraft = aircraftId; done = false; }
        if (managerId != 0 && managerId != manager) { manager = managerId; done = false; }
        if (done) return false;
        done = true;
        return true;
    }

    public void Reset()
    {
        aircraft = manager = 0;
        done = false;
    }
}

internal struct BoardEffective
{
    public ushort Voiced;
    public bool ShowStores;
    public bool ShowLamps;

    public bool DarkLamps;

    public bool ThreatLampsOnly;

    public bool SystemsCriticalOnly;
    public bool ShowSystems;
    public bool ShowGauges;
    public bool ShowTicker;

    public bool Furniture;

    public readonly bool Posts(ScopePage page, HudTone tone) => page != ScopePage.Systems || !SystemsCriticalOnly || tone == HudTone.Warning;
}

internal struct BoardOptions
{
    public const float ScaleMin = 0.6f, ScaleMax = 1.4f;

    public bool Enabled;
    public BoardLayout Layout;
    public float Scale, Shade;
    public BoardDeclutter Declutter;
    public BoardScopeMode ScopeMode;
    public bool ShowStores;
    public bool PageMissileCam;
    public bool ShowLamps, ShowGauges, ShowTicker, ShowSystems;
    public bool Sway, Corners;

    public bool CentreAlerts;

    public bool ArPath, ArDomes, ArMissiles, ArBeacons, HudFx;

    public bool Brow;

    public bool Arcs;

    public bool Boot;

    public bool Reactive;

    public float VisorSound;

    public float TextEdge;
    public const float TextEdgeMax = 0.25f;

    public static BoardOptions Default => new BoardOptions
    {
        Enabled = true, Layout = BoardLayout.Wide, Scale = 0.85f, Shade = 0f,
        Declutter = BoardDeclutter.Full, ScopeMode = BoardScopeMode.Auto,
        ShowStores = true,
        PageMissileCam = true,
        ShowLamps = true, ShowGauges = true, ShowTicker = true, ShowSystems = true,
        ArPath = false, ArDomes = false, ArMissiles = true, ArBeacons = true, HudFx = true,
        Sway = true, Corners = true, CentreAlerts = true, Brow = true, Arcs = true, Boot = true, Reactive = true, VisorSound = 0.6f, TextEdge = 0.16f,
    };

    public void Sanitize()
    {
        BoardOptions d = Default;
        ArPath = false;
        ArDomes = false;
        Scale = Fit(Scale, ScaleMin, ScaleMax, d.Scale);
        Shade = Fit(Shade, 0f, 1f, d.Shade);
        TextEdge = Fit(TextEdge, 0f, TextEdgeMax, d.TextEdge);
        VisorSound = Fit(VisorSound, 0f, 1f, d.VisorSound);
        if ((uint)Layout > (uint)BoardLayout.Stack) Layout = d.Layout;
        Declutter = BoardDeclutter.Full;

        if (ScopeMode != BoardScopeMode.Off) ScopeMode = BoardScopeMode.Auto;
    }

    private static float Fit(float value, float min, float max, float fallback) =>
        float.IsNaN(value) ? fallback : value < min ? min : value > max ? max : value;

    public readonly BoardEffective Effective()
    {
        return new BoardEffective
        {
            Voiced = (ushort)((1 << CuePriority.PageCount) - 1),
            ShowStores = ShowStores,
            ShowLamps = ShowLamps,
            DarkLamps = true,
            ThreatLampsOnly = false,
            SystemsCriticalOnly = false,
            ShowGauges = ShowGauges,
            ShowTicker = ShowTicker,
            ShowSystems = ShowSystems,
            Furniture = true,
        };
    }
}

internal sealed class BoardFrame
{
    public SystemStates Systems;

    public ThreatPicture Threat = ThreatPicture.Clear;

    public float Now;

    public float BootAge = -1f;

    public AvUnits Units = AvUnits.Metric;

    public readonly ThreatContact[] Contacts = new ThreatContact[ThreatRank.MaxRows];
    public int ContactCount;

    public byte InboundMask;

    public readonly CmStation[] Cm = new CmStation[HudCm.MaxStations];
    public int CmCount;

    public FuelState Fuel;

    public DamageState Damage;

    public bool HasTicker;
    public TickerLine Ticker;
}
