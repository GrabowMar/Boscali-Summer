using System.Collections.Generic;
using BoscaliSummer.Core.Math;
using BoscaliSummer.Features.Wing.Domain.Economy;

namespace BoscaliSummer.Features.Wing.Domain.Ground
{
    internal enum TaxiPriority : byte { TaxiIn = 0, Departing = 1, Landing = 2 }

    internal sealed class TaxiReservations
    {
        private readonly TaxiGraph graph;
        private readonly IReadOnlyDictionary<int, Vec3> positions;
        private readonly int[] nodeOwner;
        private readonly List<int>[] edgeUsers;
        private readonly int[] edgeDirection;
        private readonly bool[] blocked;
        private readonly Dictionary<int, int> waitingFor = new Dictionary<int, int>();
        private readonly Dictionary<int, int> memberWaits = new Dictionary<int, int>();
        private readonly Dictionary<int, TaxiPriority> priorities = new Dictionary<int, TaxiPriority>();
        private readonly HashSet<int> waitingOnEdge = new HashSet<int>(), noDetour = new HashSet<int>();
        private readonly List<int> seen = new List<int>();

        public TaxiReservations(TaxiGraph g, IReadOnlyDictionary<int, Vec3> positions = null)
        {
            graph = g;
            this.positions = positions;
            nodeOwner = new int[g.NodeCount];
            for (int i = 0; i < nodeOwner.Length; i++) nodeOwner[i] = -1;
            edgeUsers = new List<int>[g.EdgeCount];
            for (int i = 0; i < edgeUsers.Length; i++) edgeUsers[i] = new List<int>(4);
            edgeDirection = new int[g.EdgeCount];
            blocked = new bool[g.EdgeCount];
        }

        public int OwnerOfNode(int node) => nodeOwner[node];

        public bool Blocked(int edge) => blocked[edge];

        public int WaitingFor(int owner) => waitingFor.TryGetValue(owner, out int holder) ? holder : -1;

        public int WaitingForAny(int owner) =>
            waitingFor.TryGetValue(owner, out int holder) ? holder : memberWaits.TryGetValue(owner, out int other) ? other : -1;

        public void WaitForMember(int owner, int other)
        {
            if (other < 0) memberWaits.Remove(owner);
            else memberWaits[owner] = other;
        }

        public void Block(int edge, bool isBlocked) => blocked[edge] = isBlocked;

        public bool Against(int edge, int fromNode) =>
            edgeUsers[edge].Count > 0 && edgeDirection[edge] != (graph.EdgeFrom(edge) == fromNode ? 1 : -1);

        public bool SoleUser(int owner, int edge) =>
            edgeUsers[edge].Count == 0 || (edgeUsers[edge].Count == 1 && edgeUsers[edge][0] == owner);

        public bool TryClaimEdge(int owner, int edge, int fromNode) =>
            ClaimEdge(owner, edge, graph.EdgeFrom(edge) == fromNode ? 1 : -1);

        public void NoDetour(int owner) => noDetour.Add(owner);

        public int TryAdvance(int owner, TaxiPriority priority, IReadOnlyList<int> nodes, IReadOnlyList<int> edges, int from, int steps,
            bool claimStart = true, bool lastNode = true)
        {
            priorities[owner] = priority;
            waitingFor.Remove(owner);
            waitingOnEdge.Remove(owner);
            if (claimStart && from == 0 && nodes.Count > 0 && !ClaimNode(owner, nodes[0])) return 0;
            int granted = 0;
            for (int k = from; k < from + steps && k < edges.Count; k++)
            {
                int e = edges[k];
                int direction = graph.EdgeFrom(e) == nodes[k] ? 1 : -1;
                if (!ClaimEdge(owner, e, direction)) return granted;
                granted++;
                if (!lastNode && k == from + steps - 1) break;
                int head = ConvoyHead(e);
                if (head != owner)
                {
                    waitingFor[owner] = head;
                    waitingOnEdge.Remove(owner);
                    return granted;
                }
                if (!ClaimNode(owner, nodes[k + 1])) return granted;
                granted++;
            }
            noDetour.Remove(owner);
            return granted;
        }

        public void ReleaseNode(int owner, int node)
        {
            if (nodeOwner[node] == owner) nodeOwner[node] = -1;
        }

        public void ReleaseEdge(int owner, int edge)
        {
            if (edgeUsers[edge].Remove(owner) && edgeUsers[edge].Count == 0) edgeDirection[edge] = 0;
        }

        public void ReleaseAll(int owner)
        {
            for (int n = 0; n < nodeOwner.Length; n++)
                if (nodeOwner[n] == owner) nodeOwner[n] = -1;
            for (int e = 0; e < edgeUsers.Length; e++) ReleaseEdge(owner, e);
            waitingFor.Remove(owner);
            memberWaits.Remove(owner);
            waitingOnEdge.Remove(owner);
            noDetour.Remove(owner);
            priorities.Remove(owner);
        }

        public bool FindDeadlock(out int victim)
        {
            victim = -1;
            starts.Clear();
            starts.AddRange(waitingFor.Keys);
            starts.AddRange(memberWaits.Keys);
            foreach (int start in starts)
            {
                int at = start;
                seen.Clear();
                while (Next(at, out int next))
                {
                    seen.Add(at);
                    if (next == start)
                    {
                        victim = Victim(seen);
                        return true;
                    }
                    if (seen.Contains(next)) break;
                    at = next;
                }
            }
            return false;
        }

        private int Victim(List<int> cycle)
        {
            bool anyDetour = false;
            foreach (int o in cycle)
                if (!noDetour.Contains(o)) anyDetour = true;
            int victim = -1;
            foreach (int o in cycle)
            {
                if (anyDetour && noDetour.Contains(o)) continue;
                if (victim < 0 || Before(o, victim)) victim = o;
            }
            return victim;
        }

        private bool Before(int a, int b)
        {
            bool edgeA = waitingOnEdge.Contains(a), edgeB = waitingOnEdge.Contains(b);
            if (edgeA != edgeB) return edgeA;
            TaxiPriority pa = Priority(a), pb = Priority(b);
            return pa != pb ? pa < pb : a > b;
        }

        private readonly List<int> starts = new List<int>();

        private int ConvoyHead(int edge)
        {
            List<int> users = edgeUsers[edge];
            int first = users[0], head = first;
            if (positions == null || users.Count < 2) return first;
            float best = float.NegativeInfinity;
            foreach (int user in users)
            {
                if (!positions.TryGetValue(user, out Vec3 at)) return first;
                float progress = graph.ProgressOnEdge(edge, at) * edgeDirection[edge];
                if (progress > best + 0.01f) { best = progress; head = user; }
            }
            return head;
        }

        private bool Next(int owner, out int next) =>
            (waitingFor.TryGetValue(owner, out next) && Holds(next)) || memberWaits.TryGetValue(owner, out next);

        private TaxiPriority Priority(int owner) => priorities.TryGetValue(owner, out TaxiPriority p) ? p : TaxiPriority.TaxiIn;

        private bool Holds(int owner)
        {
            for (int n = 0; n < nodeOwner.Length; n++)
                if (nodeOwner[n] == owner) return true;
            for (int e = 0; e < edgeUsers.Length; e++)
                if (edgeUsers[e].Contains(owner)) return true;
            return false;
        }

        private bool ClaimNode(int owner, int node)
        {
            if (nodeOwner[node] == -1 || nodeOwner[node] == owner)
            {
                nodeOwner[node] = owner;
                return true;
            }
            waitingFor[owner] = nodeOwner[node];
            waitingOnEdge.Remove(owner);
            return false;
        }

        private bool ClaimEdge(int owner, int edge, int direction)
        {
            if (edgeUsers[edge].Contains(owner))
            {
                if (edgeDirection[edge] == direction) return true;
                if (edgeUsers[edge].Count == 1)
                {
                    edgeDirection[edge] = direction;
                    return true;
                }
            }
            else if (blocked[edge]) return false;
            if (edgeUsers[edge].Count > 0 && edgeDirection[edge] != direction)
            {
                int other = edgeUsers[edge][edgeUsers[edge].Count - 1];
                waitingFor[owner] = other != owner ? other : edgeUsers[edge][0];
                waitingOnEdge.Add(owner);
                return false;
            }
            edgeUsers[edge].Add(owner);
            edgeDirection[edge] = direction;
            return true;
        }
    }
}
