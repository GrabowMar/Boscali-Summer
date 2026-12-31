using BoscaliSummer.Core.State;
using BoscaliSummer.Core.Ui;
using BoscaliSummer.Core.Ui.Pure;
using BoscaliSummer.Features.Cockpit.Domain;
using BoscaliSummer.Features.Cockpit.Runtime;
using UnityEngine;

namespace BoscaliSummer.Features.Cockpit.Presentation;

/// <summary>The game's map, made wider and joined to the lower left corner: dark glass behind it, and over it where north is and a head line with the state of the match.</summary>
internal sealed class MapCorner
{
    private const float HeadH = 26f, Cut = 16f, Fade = 24f, GridAt = 0.65f, GridW = 52f;
    private const int Steps = 12;

    private readonly Transform parent;
    private AvHudHost host;
    private GlassPen glass, over;
    private NativeScreenCorners native;

    public MapCorner(Transform parent) => this.parent = parent;

    public void Frame(bool want, NativeScreenCorners corners, bool furniture)
    {
        native = corners;
        bool own = want && !MapTool.QuickMapActive;
        HudPlan plan = HudGlass.Plan;
        native.WidenMap(own, plan.Left, HudZones.MapW(plan.Width), HudZones.MapH);
        ZoneRect map = own ? native.Map : default;
        bool up = map.W > 4f && map.H > 4f;
        native.HideMapPlate(up);

        bool lit = up && GlassPen.Ready(ref glass, HudLayer.Under, "Map");
        if (glass != null && glass.Alive) glass.Show(lit ? LeftColumn.BootAlpha : 0f);
        if (lit)
        {
            // Dark enough to read the map over a cloud, thin enough to see the ground through it.
            glass.Place(map.X, map.Y, 1f);
            glass.Begin();
            float a = Mathf.Lerp(0.86f, 0.96f, TacBoardState.Shade), w = map.W, h = map.H;
            glass.Dusk(0f, 0f, w, h, a, a, a, a);
            // The shade runs out softly past the map, so it lies in the picture and not on it.
            glass.Dusk(w, 0f, Fade, h, a, 0f, 0f, a);
            glass.Dusk(0f, -Fade, w, Fade, 0f, 0f, a, a);
            glass.Dusk(w, -Fade, Fade, Fade, 0f, 0f, 0f, a);
            glass.Fill(0f, 0f, w, 2f, ScopeTone.Ink, 0.6f);
            // The inner edge is a line that dies away on its way down.
            for (int i = 0; i < Steps; i++) glass.Fill(w - 2f, i * h / Steps, 2f, h / Steps, ScopeTone.Ink, 0.6f * (1f - i / (float)Steps));
            glass.End();
        }
        Over(up && furniture, map);
    }

    // The map is one of the game's flat panels and lies over the glass, so what stands on it needs a flat canvas over it.
    private void Over(bool want, in ZoneRect map)
    {
        MissionDashboardStatus match = default;
        bool head = want && MissionState.TryReadDashboard(out match) && !match.OwnScoreboard && !string.IsNullOrEmpty(match.Name);
        float top = head ? HeadH : 0f;
        CornerLayout.MapNorth mark = want ? CornerLayout.North(CornerLayout.Map(0f, top, map.W, map.H - top, HudZones.RefHeight - map.Y - top, 1f), native.MapTurnDeg) : default;
        if ((head || mark.Present) && host == null) host = AvHudHost.Create("Boscali / Map", parent, 3);
        host?.SetVisible(head || mark.Present);
        if (!(head || mark.Present) || !GlassPen.Ready(ref over, host.Data, "North", flat: true)) return;
        host.RefreshLikeGlass();
        over.Show(LeftColumn.BootAlpha * MenuBackdrop.Left);
        over.Place(map.X, map.Y, 1f);
        over.Begin();
        if (head) Match(match, map.W);
        if (mark.Present)
        {
            over.Line(mark.X, mark.Y, mark.InX, mark.InY, ScopeTone.White);
            // The game writes the grid square at the bottom of its map: the letter stands over it instead of on it.
            float lift = mark.Side == 2 && Mathf.Abs(mark.LabelX - map.W * GridAt) < GridW ? 24f : 0f;
            over.Text(MfdStrings.Scope.N, mark.LabelX, mark.LabelY - lift, GlassType.Label, ScopeTone.White, HudAlign.Center);
        }
        over.End();
    }

    // One line: the match and its phase on the left, score and time on the right; what else it says goes below.
    private void Match(in MissionDashboardStatus m, float w)
    {
        const float pad = 12f;
        ScopeTone state = m.Ready ? ScopeTone.Ink : ScopeTone.Amber;
        bool detail = m.HasScores && !string.IsNullOrEmpty(m.Detail), phase = !string.IsNullOrEmpty(m.Phase) && m.Phase != "IN PROGRESS";
        over.Fill(0f, 0f, w - Cut, detail ? 2f * HeadH : HeadH, ScopeTone.Plate, 0.9f);
        over.Fill(0f, 0f, 4f, HeadH, state);
        float y = HeadH * 0.5f, end = w - Cut - 4f;
        if (m.HasTimer)
        {
            int seconds = Mathf.Max(0, Mathf.CeilToInt(m.RemainingSeconds));
            end -= over.Text(ScopeStr.Cat(seconds < 600 ? "0" : "", seconds / 60, seconds % 60 < 10 ? ":0" : ":", seconds % 60, null), end, y, GlassType.Label, ScopeTone.Ink, HudAlign.Right) + pad;
        }
        if (m.HasScores)
        {
            end -= over.Text(MfdStrings.Scope.Pala, end, y, GlassType.Label, ScopeTone.Ink, HudAlign.Right) + 5f;
            end -= over.Text(ScopeStr.Cat("", m.Score0, ":", m.Score1, null), end, y, GlassType.Label, ScopeTone.White, HudAlign.Right) + 5f;
            end -= over.Text(MfdStrings.Scope.Bdf, end, y, GlassType.Label, ScopeTone.Ink, HudAlign.Right) + pad;
        }
        float x = pad;
        if (phase && !detail) end -= over.Fit(m.Phase, end, y, (end - x) * 0.5f, GlassType.Label, state, HudAlign.Right) + pad;
        over.Fit(m.Name, x, y, end - x, GlassType.Label, ScopeTone.White);
        if (!detail) return;
        end = w - Cut - 4f;
        if (phase) end -= over.Fit(m.Phase, end, y + HeadH, 140f, GlassType.Label, state, HudAlign.Right) + pad;
        over.Fit(m.Detail, x, y + HeadH, end - x, GlassType.Label, ScopeTone.Ink);
    }

    public void Release()
    {
        native?.WidenMap(false, 0f, 0f, 0f);
        native?.HideMapPlate(false);
        host?.SetVisible(false);
        if (glass != null && glass.Alive) glass.Show(0f);
    }

    public void Destroy()
    {
        Release();
        host?.Destroy();
        host = null;
        over = null;
    }
}
