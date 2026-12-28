using RoadPathfinding;
using UnityEngine;

namespace BoscaliSummer.Features.Command.Presentation;

/// <summary>Draws the game's road network as pale amber lines on the 3D relief map when its Roads layer is on; the flat map shows none.</summary>
internal sealed class RoadMapOverlay : ISceneService
{
    internal static RoadMapOverlay Active { get; private set; }
    private readonly CommandSettings settings;
    public RoadMapOverlay(CommandSettings config) => settings = config;
    public void Bind() => Active = this;
    public void Unbind() { if (ReferenceEquals(Active, this)) Active = null; }
    public bool Available => MfdTerrainRelief.IsDrawing && NetworkSceneSingleton<LevelInfo>.i != null;
    public bool Visible => MfdTerrainRelief.IsDrawing ? SatelliteOverlay.RoadsOn : settings != null && settings.MapRoads.Value;
    public void SetVisible(bool visible)
    {
        if (MfdTerrainRelief.IsDrawing)
        {
            if (SatelliteOverlay.RoadsOn != visible) SatelliteOverlay.ToggleRoads();
        }
        else if (settings != null) settings.MapRoads.Value = visible;
    }
    public void ResetForScene() { }

    internal static void DrawSatellite(SatelliteInk target)
    {
        LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
        RoadNetwork network = level != null ? level.roadNetwork : null;
        if (network == null || network.roads == null) return;
        var ink = new Color32(236, 218, 173, 165);
        float spacing = Mathf.Max(25f, MfdTerrainRelief.MetresPerViewportPixel() * 4f);
        foreach (Road road in network.roads)
        {
            if (road == null || road.points == null || road.points.Count < 2) continue;
            GlobalPosition last = road.points[0];
            bool started = target.Project(last.x, last.z, out Vector2 a);
            for (int i = 1; i < road.points.Count; i++)
            {
                GlobalPosition next = road.points[i];
                float dx = next.x - last.x, dz = next.z - last.z;
                if (i != road.points.Count-1 && dx*dx + dz*dz < spacing*spacing) continue;
                if (target.Project(next.x, next.z, out Vector2 b))
                {
                    if (started) target.Add(a, b, 1.15f, ink);
                    a = b; started = true;
                }
                else started = false;
                last = next;
                if (target.Segments >= 1250) return;
            }
        }
    }
}
