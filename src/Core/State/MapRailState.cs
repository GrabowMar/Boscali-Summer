using BoscaliSummer.Core.Math;

namespace BoscaliSummer.Core.State;

/// <summary>Closest sample on a permanent baked map railway: railhead position, travel-aligned unit tangent, elevation, offset and curvature.</summary>
internal readonly struct MapRailSample
{
    public readonly Vec3 Position;
    public readonly Vec3 Forward;
    public readonly float RailheadY;
    public readonly float LateralM;
    public readonly float DistanceM;
    public readonly float Curvature;
    public readonly int LineIndex;
    public readonly bool Elevated;
    public readonly bool Loop;

    public MapRailSample(
        Vec3 position,
        Vec3 forward,
        float railheadY,
        float lateralM,
        float distanceM,
        float curvature,
        int lineIndex,
        bool elevated,
        bool loop)
    {
        Position = position;
        Forward = forward;
        RailheadY = railheadY;
        LateralM = lateralM;
        DistanceM = distanceM;
        Curvature = curvature;
        LineIndex = lineIndex;
        Elevated = elevated;
        Loop = loop;
    }
}

/// <summary>Read-only spatial query port for the active custom map's permanent railway tracks.</summary>
internal interface IMapRailPort
{
    bool HasRails { get; }
    int LineCount { get; }
    float TotalKm { get; }
    bool TrySample(Vec3 pos, Vec3 forward, float maxDistM, out MapRailSample sample);
    bool TryHeight(Vec3 pos, float maxDistM, out float railheadY);
}

/// <summary>Cross-extension port exposing the active map's permanent railways to ground trains without coupling Aircraft to World.</summary>
internal static class MapRailState
{
    internal static readonly StateSlot<IMapRailPort> PortSlot =
        new StateSlot<IMapRailPort>("World.MapRails");

    public static bool Available => PortSlot.Available;

    public static bool HasRails
    {
        get
        {
            IMapRailPort port = PortSlot.Current;
            return port != null && port.HasRails;
        }
    }

    public static bool TrySample(Vec3 pos, Vec3 forward, float maxDistM, out MapRailSample sample)
    {
        IMapRailPort port = PortSlot.Current;
        if (port != null) return port.TrySample(pos, forward, maxDistM, out sample);
        sample = default;
        return false;
    }

    public static bool TryHeight(Vec3 pos, float maxDistM, out float railheadY)
    {
        IMapRailPort port = PortSlot.Current;
        if (port != null) return port.TryHeight(pos, maxDistM, out railheadY);
        railheadY = 0f;
        return false;
    }

    public static void ResetForScene()
    {
    }

    public static void ClearBindings() => PortSlot.Unbind();
}
