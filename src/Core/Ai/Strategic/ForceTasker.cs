using BoscaliSummer.Core.Math;
using BoscaliSummer.Core.State;

namespace BoscaliSummer.Core.Ai.Strategic;

internal readonly struct GroupFacts
{
    public readonly int Id;
    public readonly float X, Z;
    public readonly bool Usable;
    public readonly bool Held;
    public readonly bool Wave;

    public GroupFacts(int id, float x, float z, bool usable, bool held, bool wave)
    {
        Id = id;
        X = x;
        Z = z;
        Usable = usable;
        Held = held;
        Wave = wave;
    }
}

internal readonly struct OpenGroup
{
    public readonly int Id;
    public readonly float LeaderX, LeaderZ;
    public readonly int Members;
    public readonly float AgeSeconds;

    public OpenGroup(int id, float leaderX, float leaderZ, int members, float ageSeconds)
    {
        Id = id;
        LeaderX = leaderX;
        LeaderZ = leaderZ;
        Members = members;
        AgeSeconds = ageSeconds;
    }
}

internal static class GroundTasking
{
    public const float ReachMeters = 20000f;
    public const float HeldReachMeters = 25000f;
    public const float FrontReachMeters = FrontlineSolver.FrontReachMeters;
    public const float WaveSeconds = 120f;

    public static int Quota(TheaterOpKind kind, int usable) =>
        usable <= 0 ? 0 : kind == TheaterOpKind.Recon ? 1 : (int)((2L * usable + 2) / 3);

    public static int Choose(GroupFacts[] groups, int count, float fixX, float fixZ, TheaterOpKind kind, bool[] chosen)
    {
        if (groups == null || chosen == null || count <= 0 || count > groups.Length || count > chosen.Length) return 0;
        int inReach = 0, taken = 0;
        for (int i = 0; i < count; i++)
        {
            chosen[i] = false;
            if (!groups[i].Usable) continue;
            if (groups[i].Wave) { chosen[i] = true; taken++; }
            else if (InReach(groups[i], fixX, fixZ)) inReach++;
        }
        int quota = Quota(kind, inReach);
        for (int picked = 0; picked < quota; picked++)
        {
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                if (chosen[i] || groups[i].Wave || !InReach(groups[i], fixX, fixZ)) continue;
                if (best < 0 || Before(groups[i], groups[best], fixX, fixZ)) best = i;
            }
            if (best < 0) break;
            chosen[best] = true;
            taken++;
        }
        return taken;
    }

    public static int NearestFront(float x, float z, float[] frontX, float[] frontZ, int count) =>
        FrontlineSolver.NearestFront(x, z, frontX, frontZ, count);

    private static bool InReach(GroupFacts group, float fixX, float fixZ)
    {
        if (!group.Usable) return false;
        float reach = group.Held ? HeldReachMeters : ReachMeters;
        return Scalar.Distance2DSquared(group.X, group.Z, fixX, fixZ) <= reach * reach;
    }

    private static bool Before(GroupFacts a, GroupFacts b, float fixX, float fixZ)
    {
        if (a.Held != b.Held) return a.Held;
        float da = Scalar.Distance2DSquared(a.X, a.Z, fixX, fixZ), db = Scalar.Distance2DSquared(b.X, b.Z, fixX, fixZ);
        if (da != db) return da < db;
        return a.Id < b.Id;
    }
}

internal static class GroupFormation
{
    public const float JoinSeconds = 20f;
    public const float JoinRadiusMeters = 800f;
    public const float StragglerRadiusMeters = 3000f;

    public static int Pick(OpenGroup[] open, int count, float x, float z)
    {
        if (open == null || count <= 0 || count > open.Length) return -1;
        int best = -1;
        float bestSquare = 0f;
        for (int i = 0; i < count; i++)
        {
            OpenGroup group = open[i];
            if (group.Members >= FrontlineSolver.GroupSize) continue;
            float reach = group.AgeSeconds < JoinSeconds ? JoinRadiusMeters : StragglerRadiusMeters;
            float dx = group.LeaderX - x, dz = group.LeaderZ - z;
            float square = dx * dx + dz * dz;
            if (!(square <= reach * reach)) continue;
            if (best >= 0 && (square > bestSquare || square == bestSquare && group.Id > open[best].Id)) continue;
            best = i;
            bestSquare = square;
        }
        return best;
    }

    public static int FreeLane(int usedMask)
    {
        for (int lane = 0; lane < FrontlineSolver.GroupSize; lane++)
            if ((usedMask & (1 << lane)) == 0) return lane;
        return -1;
    }
}
