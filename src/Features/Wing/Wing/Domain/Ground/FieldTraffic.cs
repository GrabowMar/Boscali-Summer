using System;
using System.Collections.Generic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Ground
{
    internal sealed class FieldTraffic
    {
        public static float DeadlockPeriod = 1f, RunwayMargin = 5f, BlockSeconds = 20f, BlockCorridor = 10f, StandingRadius = 3f;
        public static float PassedRadius = 20f, HoldingRadius = 20f;

        public static float LandingHoldMaxSeconds = 300f;

        public static float RelocationGuardSeconds = 20f;

        public readonly AirbaseSample Field;
        public readonly TaxiGraph Graph;
        public readonly TaxiReservations Reservations;
        public readonly DepartureSequencer Departures = new DepartureSequencer();
        public readonly int RunwayIndex;
        public readonly bool Reverse;
        public readonly List<Vec3> Obstacles = new List<Vec3>();

        public readonly List<Vec3> Vehicles = new List<Vec3>();
        private readonly Dictionary<int, Vec3> positions = new Dictionary<int, Vec3>();
        private readonly Dictionary<int, int> waitsFor = new Dictionary<int, int>();
        private readonly Dictionary<int, int> stands = new Dictionary<int, int>();
        private readonly Dictionary<int, Route> routes = new Dictionary<int, Route>();

        private struct Route
        {
            public IReadOnlyList<int> Nodes, Edges;
            public int Step;
        }
        private List<Vec3> standing = new List<Vec3>(), nextStanding = new List<Vec3>();
        private List<float> standingFor = new List<float>(), nextStandingFor = new List<float>();
        private readonly bool[] blockedHere;
        private float sinceCheck;
        private int lander = -1;
        private float clock;
        private readonly List<RelocationMark> relocations = new List<RelocationMark>();

        private struct RelocationMark
        {
            public int Owner;
            public Vec3 At;
            public float Until;
        }
        private readonly HashSet<int> onRunway = new HashSet<int>();
        private float landerSince;

        public FieldTraffic(AirbaseSample field, int runwayIndex, bool reverse)
        {
            Field = field;
            Graph = TaxiGraph.Build(field);
            Reservations = new TaxiReservations(Graph, positions);
            blockedHere = new bool[Graph.EdgeCount];
            RunwayIndex = runwayIndex;
            Reverse = reverse;
        }

        public RunwaySample Runway => Field.Runways[RunwayIndex];

        public int Victim { get; private set; } = -1;

        public static bool TryPickRunway(AirbaseSample field, out int index, out bool reverse)
        {
            for (int r = 0; r < field.Runways.Length; r++)
            {
                RunwaySample runway = field.Runways[r];
                if (!runway.Takeoff) continue;
                index = r;
                bool startAccess = HasTaxiAccess(field, runway, runway.Start), endAccess = HasTaxiAccess(field, runway, runway.End);
                reverse = runway.Reversable && (startAccess != endAccess ? endAccess : EndNearer(field, r));
                return true;
            }
            index = -1;
            reverse = false;
            return false;
        }

        private static bool EndNearer(AirbaseSample field, int r)
        {
            TaxiGraph g = TaxiGraph.Build(field);
            float start = MeanRoute(field, g, g.HoldShort(r, false)), end = MeanRoute(field, g, g.HoldShort(r, true));
            if (start < float.MaxValue || end < float.MaxValue) return end < start;
            RunwaySample runway = field.Runways[r];
            return (runway.End - field.Center).Horizontal.Length < (runway.Start - field.Center).Horizontal.Length;
        }

        private static float MeanRoute(AirbaseSample field, TaxiGraph g, int hold)
        {
            var nodes = new List<int>();
            var edges = new List<int>();
            float sum = 0f;
            int n = 0;
            for (int i = 0; i < field.Hangars.Length + field.ServicePoints.Length; i++)
            {
                int start = i < field.Hangars.Length ? g.HangarExit(i) : g.ServiceNode(i - field.Hangars.Length);
                if (hold < 0 || !TaxiRouter.Route(g, start, hold, null, nodes, edges)) continue;
                foreach (int e in edges) sum += g.EdgeLength(e);
                n++;
            }
            return n > 0 ? sum / n : float.MaxValue;
        }

        private static bool HasTaxiAccess(AirbaseSample field, RunwaySample runway, Vec3 threshold)
        {
            foreach (WingPose entry in runway.Entries)
                if (!runway.Contains(entry.Pos, TaxiGraph.EntryClearance) &&
                    (entry.Pos - threshold).Horizontal.Length < TaxiGraph.EntrySearchRadius) return true;
            foreach (Vec3[] road in field.Roads)
                if (road != null && road.Length >= 2)
                    foreach (Vec3 p in road)
                        if (!runway.Contains(p, TaxiGraph.HoldShortClear) &&
                            (p - threshold).Horizontal.Length < TaxiGraph.EntrySearchRadius) return true;
            return false;
        }

        public void Report(int owner, Vec3 pos) => positions[owner] = pos;

        public string Describe()
        {
            var sb = new System.Text.StringBuilder(Departures.Describe());
            sb.Append(" claims=[");
            bool first = true;
            for (int n = 0; n < Graph.NodeCount; n++)
            {
                int o = Reservations.OwnerOfNode(n);
                if (o < 0) continue;
                sb.Append(first ? "" : ",").Append('n').Append(n).Append(':').Append(o);
                first = false;
            }
            sb.Append("] blocked=[");
            first = true;
            for (int e = 0; e < Graph.EdgeCount; e++)
            {
                if (!Reservations.Blocked(e)) continue;
                sb.Append(first ? "" : ",").Append('e').Append(e);
                first = false;
            }
            sb.Append("] waits=[");
            first = true;
            foreach (KeyValuePair<int, int> w in waitsFor)
            {
                if (w.Value < 0) continue;
                sb.Append(first ? "" : ",").Append(w.Key).Append('>').Append(w.Value);
                first = false;
            }
            sb.Append("] obstacles=[");
            for (int i = 0; i < Obstacles.Count; i++)
                sb.Append(i == 0 ? "" : ",").Append('(').Append(Whole(Obstacles[i].X)).Append(',').Append(Whole(Obstacles[i].Z)).Append(')');
            sb.Append("] victim=").Append(Victim);
            return sb.ToString();
        }

        private static string Whole(float v) => ((int)Math.Round(v)).ToString(System.Globalization.CultureInfo.InvariantCulture);

        public void ReportArriving(int owner, bool onTheRunway)
        {
            if (onTheRunway) onRunway.Add(owner);
            else onRunway.Remove(owner);
        }

        public bool TryClaimLanding(int owner, float time)
        {
            if (lander >= 0 && lander != owner && time - landerSince < LandingHoldMaxSeconds) return false;
            if (lander != owner) landerSince = time;
            lander = owner;
            return true;
        }

        public void NoteRelocation(int owner, Vec3 at) =>
            relocations.Add(new RelocationMark { Owner = owner, At = at, Until = clock + RelocationGuardSeconds });

        public bool RelocatedNear(Vec3 at, float radius, int except)
        {
            foreach (RelocationMark m in relocations)
                if (m.Owner != except && m.Until > clock && (m.At - at).Horizontal.Length < radius) return true;
            return false;
        }

        public void ReleaseLanding(int owner)
        {
            if (lander == owner) lander = -1;
        }

        public bool OtherLinesUpFirst(int owner, Vec3 pos)
        {
            int hold = Graph.HoldShort(RunwayIndex, Reverse);
            if (hold < 0) return false;
            Vec3 at = Graph.NodePos(hold);
            float mine = Math.Min((pos - at).Horizontal.Length, HoldingRadius);
            foreach (KeyValuePair<int, Vec3> m in positions)
                if (m.Key != owner && Departures.WaitingToLineUp(m.Key) && (m.Value - at).Horizontal.Length < mine) return true;
            return false;
        }

        public Dictionary<int, Vec3> Positions => positions;

        public int WaitsFor(int owner) => waitsFor.TryGetValue(owner, out int other) ? other : -1;

        public void ReportWait(int owner, int other)
        {
            waitsFor[owner] = other;
            Reservations.WaitForMember(owner, other);
        }

        public bool StandFree(int node, int owner)
        {
            foreach (KeyValuePair<int, int> s in stands)
                if (s.Value == node && s.Key != owner) return false;
            return true;
        }

        public void TakeStand(int owner, int node) => stands[owner] = node;

        public void ReportRoute(int owner, IReadOnlyList<int> nodes, IReadOnlyList<int> edges, int step) =>
            routes[owner] = new Route { Nodes = nodes, Edges = edges, Step = step };

        public bool RouteAhead(int owner, int node)
        {
            if (!routes.TryGetValue(owner, out Route r)) return false;
            if (positions.TryGetValue(owner, out Vec3 at) && (at - Graph.NodePos(node)).Horizontal.Length < PassedRadius) return true;
            for (int i = Math.Max(0, r.Step + 1); i < r.Nodes.Count; i++)
                if (r.Nodes[i] == node) return true;
            return false;
        }

        public bool RouteUses(int owner, int edge)
        {
            if (!routes.TryGetValue(owner, out Route r)) return false;
            for (int i = Math.Max(0, r.Step); i < r.Edges.Count; i++)
                if (r.Edges[i] == edge) return true;
            return false;
        }

        public void LeaveStand(int owner) => stands.Remove(owner);

        public bool Occupied(Vec3 at, float radius, int except)
        {
            foreach (KeyValuePair<int, Vec3> p in positions)
                if (p.Key != except && (p.Value - at).Horizontal.Length < radius) return true;
            foreach (Vec3 o in Obstacles)
                if ((o - at).Horizontal.Length < radius) return true;
            return false;
        }

        public void Step(float dt)
        {
            clock += dt;
            for (int i = relocations.Count - 1; i >= 0; i--)
                if (relocations[i].Until <= clock) relocations.RemoveAt(i);
            bool busy = false;
            foreach (Vec3 o in Obstacles)
                if (Runway.Contains(o, RunwayMargin)) busy = true;
            foreach (int owner in onRunway)
                if (positions.TryGetValue(owner, out Vec3 at) && Runway.Contains(at, RunwayMargin)) busy = true;
            Departures.RunwayBusy = busy;
            TrackStanding(dt);
            sinceCheck += dt;
            if (sinceCheck < DeadlockPeriod) return;
            sinceCheck = 0f;
            BlockWhereStanding();
            Victim = Reservations.FindDeadlock(out int victim) ? victim : -1;
        }

        private void TrackStanding(float dt)
        {
            nextStanding.Clear();
            nextStandingFor.Clear();
            foreach (Vec3 o in Obstacles)
            {
                float since = 0f;
                for (int i = 0; i < standing.Count; i++)
                    if ((standing[i] - o).Horizontal.Length < StandingRadius) since = Math.Max(since, standingFor[i] + dt);
                nextStanding.Add(o);
                nextStandingFor.Add(since);
            }
            (standing, nextStanding) = (nextStanding, standing);
            (standingFor, nextStandingFor) = (nextStandingFor, standingFor);
        }

        private void BlockWhereStanding()
        {
            for (int e = 0; e < Graph.EdgeCount; e++)
            {
                bool block = false;
                for (int i = 0; i < standing.Count && !block; i++)
                    block = standingFor[i] >= BlockSeconds && Near(Graph.EdgePoints(e), standing[i], BlockCorridor);
                if (block == blockedHere[e]) continue;
                blockedHere[e] = block;
                Reservations.Block(e, block);
            }
        }

        private static bool Near(Vec3[] polyline, Vec3 p, float radius)
        {
            Vec3 q = p.Horizontal;
            for (int k = 1; k < polyline.Length; k++)
            {
                Vec3 a = polyline[k - 1].Horizontal, ab = polyline[k].Horizontal - a;
                float len2 = ab.SqrLength;
                float t = len2 < 1e-6f ? 0f : Scalar.Clamp01(Vec3.Dot(q - a, ab) / len2);
                if ((a + ab * t - q).Length < radius) return true;
            }
            return false;
        }

        public void ConsumeVictim(int owner)
        {
            if (Victim == owner) Victim = -1;
        }

        public void NoDetour(int owner) => Reservations.NoDetour(owner);

        public void Leave(int owner)
        {
            Reservations.ReleaseAll(owner);
            Departures.Remove(owner);
            positions.Remove(owner);
            waitsFor.Remove(owner);
            stands.Remove(owner);
            routes.Remove(owner);
            ConsumeVictim(owner);
            ReleaseLanding(owner);
            onRunway.Remove(owner);
        }
    }
}
