using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>Around the game's map at the bottom left: where north is, dark glass instead of the game's plate, and the state of the match on its right.</summary>
internal sealed class MapCorner
{
    private const float CaptionX = 22f, CaptionW = 300f;

    private readonly Transform parent;
    private AvHudHost host;
    private GlassPen glass, north;
    private NativeScreenCorners native;

    public MapCorner(Transform parent) => this.parent = parent;

    public void Frame(bool want, NativeScreenCorners corners, bool furniture)
    {
        native = corners;
        ZoneRect map = want && !MapTool.QuickMapActive ? native.Map : default;
        bool up = map.W > 4f && map.H > 4f;
        native.HideMapPlate(up);

        MissionDashboardStatus match = default;
        bool shaded = up && TacBoardState.Shade > 0.01f;
        bool caption = up && furniture && MissionState.TryReadDashboard(out match) && !match.OwnScoreboard && !string.IsNullOrEmpty(match.Name);
        bool lit = (shaded || caption) && GlassPen.Ready(ref glass, HudLayer.Under, "Map");
        if (glass != null && glass.Alive) glass.Show(lit ? LeftColumn.BootAlpha : 0f);
        if (lit)
        {
            glass.Place(map.X, map.Y, 1f);
            glass.Begin();
            if (shaded) glass.Glass(-8f, -8f, map.W + 16f, map.H + 16f, 16f, TacBoardState.Shade);
            glass.Halo = true;
            if (caption) Match(match, map.W + CaptionX);
            glass.End();
        }
        North(up && furniture, map);
    }

    private void Match(in MissionDashboardStatus m, float x)
    {
        ScopeTone state = m.Ready ? ScopeTone.Ink : ScopeTone.Amber;
        float y = 14f, end = x + glass.Fit(m.Name, x, y, CaptionW, GlassType.Body, ScopeTone.Hi) + 10f;
        glass.Fill(x - 10f, y - 8f, 4f, 16f, state);
        if (!string.IsNullOrEmpty(m.Phase) && m.Phase != "IN PROGRESS") glass.Fit(m.Phase, end, y, x + CaptionW - end, GlassType.Label, state);
        // A mode without scores has a detail that never changes, so it gets no lines.
        if (!m.HasScores) return;
        y += 26f;
        float space = glass.Width(1, GlassType.Label);
        end = x + glass.Text(MfdStrings.Scope.Bdf, x, y, GlassType.Label, ScopeTone.Dim) + space;
        end += glass.Text(ScopeStr.Cat("", m.Score0, " : ", m.Score1, null), end, y, GlassType.Body, ScopeTone.Hi) + space;
        end += glass.Text(MfdStrings.Scope.Pala, end, y, GlassType.Label, ScopeTone.Dim) + 2f * space;
        if (m.HasTimer)
        {
            int seconds = Mathf.Max(0, Mathf.CeilToInt(m.RemainingSeconds));
            end += glass.Text(ScopeStr.Cat(seconds < 600 ? "0" : "", seconds / 60, seconds % 60 < 10 ? ":0" : ":", seconds % 60, null), end, y, GlassType.Body) + space;
            glass.Text(MfdStrings.Scope.Left, end, y, GlassType.Label, ScopeTone.Dim);
        }
        glass.Fit(m.Detail, x, y + 24f, CaptionW, GlassType.Label, ScopeTone.Ink);
    }

    // The map is one of the game's flat panels and lies over the glass, so its north mark needs a flat canvas over it.
    private void North(bool want, in ZoneRect map)
    {
        CornerLayout.MapNorth mark = want ? CornerLayout.North(CornerLayout.Map(0f, 0f, map.W, map.H, HudZones.RefHeight - map.Y, 1f), native.MapTurnDeg) : default;
        if (mark.Present && host == null) host = AvHudHost.Create("Boscali / Map", parent, 3);
        host?.SetVisible(mark.Present);
        if (!mark.Present || !GlassPen.Ready(ref north, host.Data, "North", flat: true)) return;
        host.RefreshLikeGlass();
        north.Show(LeftColumn.BootAlpha);
        north.Place(map.X, map.Y, 1f);
        north.Begin();
        north.Line(mark.X, mark.Y, mark.InX, mark.InY, ScopeTone.Hi);
        north.Text(MfdStrings.Scope.N, mark.LabelX, mark.LabelY, GlassType.Label, ScopeTone.Hi, GlassAlign.Center);
        north.End();
    }

    public void Release()
    {
        native?.HideMapPlate(false);
        host?.SetVisible(false);
        if (glass != null && glass.Alive) glass.Show(0f);
    }

    public void Destroy()
    {
        Release();
        host?.Destroy();
        host = null;
        north = null;
    }
}
