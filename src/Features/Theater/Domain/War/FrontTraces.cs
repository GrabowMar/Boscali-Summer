using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Ai.Strategic;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Features.Theater.Domain.War;

/// <summary>
/// The war's control zones and the front line drawn between them come from one grid, so the map cannot show two
/// different borders. A fought-over road that crosses no border on land (a sea lane, a neutral town) gets a short bar.
/// </summary>
internal sealed class FrontTraces
{
    private const float RoadReachM = 12000f;
    private const float OwnRoadM = 25000f; // a border farther than this from every fought-over road belongs to no front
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
            if (!link.IsContested || !WarMapRoute.TryZone(in snapshot, link.ZoneA, out WarZoneView a) ||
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
            foreach (int id in snapshot.FrontLines[l].LinkIds)
                for (int i = 0; i < snapshot.Links.Count; i++)
                {
                    if (snapshot.Links[i].Id != id) continue;
                    roads.Add(new Road(snapshot.Links[i], l));
                    break;
                }

        int traces = grid != null ? grid.CopyFrontlineTraces(points, lengths, pressures) : 0;
        for (int t = 0, at = 0; t < traces; at += lengths[t++])
        {
            trace.Clear();
            for (int p = 0; p < lengths[t]; p++) trace.Add((points[at + p].X, points[at + p].Z));
            (float X, float Z)[] border = FrontLineGeometry.SmoothPolylineChaikin(trace);
            if (border.Length < 2) continue;
            if (OwnGroundOnLeft(grid, border)) Array.Reverse(border);
            Split(in snapshot, border, side, output);
        }
        int borders = output.Count;
        for (int r = 0; r < roads.Count; r++)
            if (NeedsBar(in snapshot, roads[r], borders, output)) AddBar(in snapshot, roads[r], side, output);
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
        int start = 0, owner = NearestLine(in snapshot, border[0].X, border[0].Z, side);
        for (int i = 1; i < border.Length; i++)
        {
            int next = NearestLine(in snapshot, border[i].X, border[i].Z, side);
            if (next == owner && i < border.Length - 1) continue;
            var stretch = new WarPoint[i - start + 1];
            for (int p = 0; p < stretch.Length; p++) stretch[p] = new WarPoint(border[start + p].X, border[start + p].Z);
            WarFrontLineView line = owner >= 0 ? snapshot.FrontLines[owner] : new WarFrontLineView(0, side, side == 1 ? (byte)2 : (byte)1, null, null);
            output.Add(new WarFrontLineView(line.ComponentId, side, line.SideA == side ? line.SideB : line.SideA, stretch, line.LinkIds));
            start = i;
            owner = next;
        }
    }

    private int NearestLine(in WarSnapshotView snapshot, float x, float z, byte side)
    {
        int nearest = -1;
        float best = OwnRoadM * OwnRoadM;
        for (int r = 0; r < roads.Count; r++)
        {
            WarFrontLineView line = snapshot.FrontLines[roads[r].Line];
            if (line.SideA == 0 || line.SideB == 0 || (line.SideA != side && line.SideB != side)) continue;
            float distance = DistanceSq(roads[r], x, z);
            if (distance < best) (best, nearest) = (distance, roads[r].Line);
        }
        return nearest;
    }

    private static float DistanceSq(in Road road, float x, float z) =>
        (road.X - x) * (road.X - x) + (road.Z - z) * (road.Z - z);

    private static bool NeedsBar(in WarSnapshotView snapshot, in Road road, int borders, List<WarFrontLineView> lines)
    {
        int component = snapshot.FrontLines[road.Line].ComponentId;
        for (int i = 0; i < borders; i++)
        {
            if (lines[i].ComponentId != component) continue;
            if (!road.Link.IsSeaOrAirFallback) return false;
            foreach (WarPoint p in lines[i].Points)
                if (DistanceSq(in road, p.X, p.Z) < CrossedM * CrossedM) return false;
        }
        return true;
    }

    private static void AddBar(in WarSnapshotView snapshot, in Road road, byte side, List<WarFrontLineView> output)
    {
        WarFrontLineView line = snapshot.FrontLines[road.Line];
        float dx = road.Link.HoldB.X - road.Link.HoldA.X, dz = road.Link.HoldB.Z - road.Link.HoldA.Z;
        float length = MathF.Sqrt(dx * dx + dz * dz);
        if (length < 1f || !WarMapRoute.TryZone(in snapshot, road.Link.ZoneA, out WarZoneView a)) return;
        (byte sideA, byte sideB) = line.SideB == side ? (line.SideB, line.SideA) : (line.SideA, line.SideB);
        float half = Math.Clamp(road.Link.LengthM * WarRules.LinkWingLengthFraction,
            WarRules.MinLinkWingHalfSpanM, WarRules.MaxLinkWingHalfSpanM) / length;
        if (a.Owner != sideA) half = -half;
        float barX = dz * half, barZ = -dx * half;
        output.Add(new WarFrontLineView(line.ComponentId, sideA, sideB, new[]
        {
            new WarPoint(road.X - barX, road.Z - barZ), new WarPoint(road.X, road.Z), new WarPoint(road.X + barX, road.Z + barZ),
        }, line.LinkIds));
    }
}
