using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>
/// The war's control zones and the front line drawn between them come from one grid, so the map cannot show two
/// different borders. Only a land front has a line: none runs through water, and a sea lane holds no ground on either coast.
/// </summary>
internal sealed class FrontTraces
{
    private const float RoadReachM = 12000f;
    private const float OwnRoadM = 25000f; // a border farther than this from every fought-over road belongs to no front
    private const float ShortestM = 6000f; // a shorter border is a cape or a lone patch, unless it crosses such a road
    private const float CrossedM = 5000f;

    private readonly struct Road
    {
        public readonly WarLinkView Link;
        public readonly int Line;
        public readonly float X, Z;

        public Road(in WarLinkView link, int line)
        {
            Link = link;
            Line = line;
            X = (link.HoldA.X + link.HoldB.X) * 0.5f;
            Z = (link.HoldA.Z + link.HoldB.Z) * 0.5f;
        }
    }

    private readonly FrontlineTracePoint[] points = new FrontlineTracePoint[FrontlineTraceLimits.MaximumPoints];
    private readonly int[] lengths = new int[FrontlineTraceLimits.MaximumTraces];
    private readonly float[] pressures = new float[FrontlineTraceLimits.MaximumTraces];
    private readonly List<(float X, float Z)> trace = new List<(float X, float Z)>(256);
    private readonly List<Road> roads = new List<Road>(16);

    /// <summary>Puts every zone on the grid, and both owners of a fought-over road right up to its front line.</summary>
    public static void Seed(TacticalSectorGrid grid, in WarSnapshotView snapshot, byte side)
    {
        for (int i = 0; i < snapshot.Zones.Count; i++)
        {
            WarZoneView zone = snapshot.Zones[i];
            bool airbase = zone.Kind == WarZoneKind.Airbase;
            grid.RegisterNode(zone.Id, zone.Name, zone.X, zone.Z, Control(zone.Owner, side),
                airbase ? 0f : Math.Clamp(zone.RadiusM * 4.5f, 9000f, 20000f), airbase);
        }
        for (int i = 0; i < snapshot.Links.Count; i++)
        {
            WarLinkView link = snapshot.Links[i];
            if (!link.IsContested || link.IsSeaOrAirFallback || !WarMapRoute.TryZone(in snapshot, link.ZoneA, out WarZoneView a) ||
                !WarMapRoute.TryZone(in snapshot, link.ZoneB, out WarZoneView b) || a.Owner == 0 || b.Owner == 0) continue;
            grid.RegisterNode(-2 * link.Id - 1, a.Name, link.HoldA.X, link.HoldA.Z, Control(a.Owner, side), RoadReachM, false);
            grid.RegisterNode(-2 * link.Id - 2, b.Name, link.HoldB.X, link.HoldB.Z, Control(b.Owner, side), RoadReachM, false);
        }
    }

    private static SectorControl Control(byte owner, byte side) =>
        owner == 0 ? SectorControl.Neutral : owner == side ? SectorControl.Friendly : SectorControl.Hostile;

    /// <summary>
    /// The lines to draw. SideA is the viewer's side where it takes part, and lies to the right of the direction the
    /// points run in.
    /// </summary>
    public void Build(in WarSnapshotView snapshot, TacticalSectorGrid grid, byte side, List<WarFrontLineView> output)
    {
        output.Clear();
        roads.Clear();
        for (int l = 0; l < snapshot.FrontLines.Count; l++)
        {
            WarFrontLineView line = snapshot.FrontLines[l];
            if (line.SideA == 0 || line.SideB == 0 || (line.SideA != side && line.SideB != side)) continue;
            foreach (int id in line.LinkIds)
                for (int i = 0; i < snapshot.Links.Count; i++)
                {
                    if (snapshot.Links[i].Id != id) continue;
                    if (!snapshot.Links[i].IsSeaOrAirFallback) roads.Add(new Road(snapshot.Links[i], l));
                    break;
                }
        }

        int traces = grid != null ? grid.CopyFrontlineTraces(points, lengths, pressures) : 0;
        for (int t = 0, at = 0; t < traces; at += lengths[t++])
        {
            trace.Clear();
            for (int p = 0; p < lengths[t]; p++) trace.Add((points[at + p].X, points[at + p].Z));
            (float X, float Z)[] border = FrontLineGeometry.SmoothPolylineChaikin(trace);
            if (border.Length < 2 || !IsFront(border)) continue;
            if (OwnGroundOnLeft(grid, border)) Array.Reverse(border);
            Split(in snapshot, border, side, output);
        }
    }

    private bool IsFront((float X, float Z)[] border)
    {
        float metres = 0f;
        for (int i = 0; i < border.Length; i++)
        {
            foreach (Road road in roads)
                if (DistanceSq(road, border[i].X, border[i].Z) < CrossedM * CrossedM) return true;
            if (i == 0) continue;
            float dx = border[i].X - border[i - 1].X, dz = border[i].Z - border[i - 1].Z;
            metres += MathF.Sqrt(dx * dx + dz * dz);
        }
        return metres >= ShortestM;
    }

    private static bool OwnGroundOnLeft(TacticalSectorGrid grid, (float X, float Z)[] border)
    {
        float vote = 0f;
        for (int i = 1; i < border.Length; i++)
        {
            float dx = border[i].X - border[i - 1].X, dz = border[i].Z - border[i - 1].Z;
            float length = MathF.Sqrt(dx * dx + dz * dz);
            if (length < 1f) continue;
            float x = border[i].X - dx * 0.5f, z = border[i].Z - dz * 0.5f, reach = grid.CellSize / length;
            vote += Hold(grid, x - dz * reach, z + dx * reach) - Hold(grid, x + dz * reach, z - dx * reach);
        }
        return vote > 0f;
    }

    private static float Hold(TacticalSectorGrid grid, float x, float z) =>
        grid.WorldToCell(x, z, out int col, out int row) ? grid.GetSectorHoldStrength(col, row) : 0f;

    // One border can run through several fronts: each stretch goes to the front whose road is nearest.
    private void Split(in WarSnapshotView snapshot, (float X, float Z)[] border, byte side, List<WarFrontLineView> output)
    {
        int start = 0, owner = NearestLine(border[0].X, border[0].Z);
        for (int i = 1; i < border.Length; i++)
        {
            int next = NearestLine(border[i].X, border[i].Z);
            if (next == owner && i < border.Length - 1) continue;
            var stretch = new WarPoint[i - start + 1];
            for (int p = 0; p < stretch.Length; p++) stretch[p] = new WarPoint(border[start + p].X, border[start + p].Z);
            WarFrontLineView line = owner >= 0 ? snapshot.FrontLines[owner] : new WarFrontLineView(0, side, side == 1 ? (byte)2 : (byte)1, null, null);
            output.Add(new WarFrontLineView(line.ComponentId, side, line.SideA == side ? line.SideB : line.SideA, stretch, line.LinkIds));
            start = i;
            owner = next;
        }
    }

    private int NearestLine(float x, float z)
    {
        int nearest = -1;
        float best = OwnRoadM * OwnRoadM;
        for (int r = 0; r < roads.Count; r++)
        {
            float distance = DistanceSq(roads[r], x, z);
            if (distance < best) (best, nearest) = (distance, roads[r].Line);
        }
        return nearest;
    }

    private static float DistanceSq(in Road road, float x, float z) =>
        (road.X - x) * (road.X - x) + (road.Z - z) * (road.Z - z);
}
