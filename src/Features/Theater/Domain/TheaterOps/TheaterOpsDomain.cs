using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Theater.Domain.TheaterOps;

internal static class PickLock
{
    internal static TheaterCommandCode? Check(bool pickedByStaff, float now, float lockUntil, ulong pickedById, ulong actorId, out float secondsLeft)
    {
        secondsLeft = 0f;
        if (pickedByStaff || actorId == pickedById || !(now < lockUntil)) return null;
        secondsLeft = lockUntil - now;
        return TheaterCommandCode.Locked;
    }
}

internal static class DrawnPlan
{
    public const float MinimumMetres = TheaterDrawLimits.MinimumMetres, MaximumMetres = TheaterDrawLimits.MaximumMetres,
        SnapMetres = TheaterDrawLimits.SnapMetres, OwnHold = 0.25f;

    public const float WorldLimit = 500000f;

    public static bool Valid(float sx, float sz, float ox, float oz)
    {
        if (!Inside(sx) || !Inside(sz) || !Inside(ox) || !Inside(oz)) return false;
        float dx = ox - sx, dz = oz - sz, d2 = dx * dx + dz * dz;
        return d2 >= MinimumMetres * MinimumMetres && d2 <= MaximumMetres * MaximumMetres;
    }

    public static TheaterOpKind KindAt(bool hasHold, float hold) =>
        hasHold && !float.IsNaN(hold) && hold >= OwnHold ? TheaterOpKind.Defend : TheaterOpKind.Assault;

    private static bool Inside(float v) => !float.IsNaN(v) && !float.IsInfinity(v) && Math.Abs(v) <= WorldLimit;
}

internal sealed class StaffLog
{
    internal const int MaximumEntries = 8;
    internal const int MaximumTextLength = 64;

    private readonly List<string> entries = new List<string>(MaximumEntries);

    public IReadOnlyList<string> Entries => entries;
    public int Count => entries.Count;

    public bool Add(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        string line = text.Length > MaximumTextLength ? text.Substring(0, MaximumTextLength) : text;
        if (entries.Count > 0 && entries[0] == line) return false;
        entries.Insert(0, line);
        while (entries.Count > MaximumEntries) entries.RemoveAt(entries.Count - 1);
        return true;
    }
}

internal sealed class WaveLedger
{
    internal const int CreditsPerWave = 3, MaximumCredits = 6;

    internal int Credits { get; private set; }
    internal int Bought { get; private set; }
    internal bool Owed => Credits >= CreditsPerWave;

    internal bool Credit()
    {
        if (Credits >= MaximumCredits) return false;
        Credits++;
        return true;
    }

    internal void Spend()
    {
        if (!Owed) return;
        Credits -= CreditsPerWave;
        Bought++;
    }
}

internal enum NavalRole { Patrol, Screen, CoastalSupport, Withdraw }

internal static class NavalTask
{
    internal const float AssignmentRadius = 12000f;

    internal static void Position(NavalRole role, float x, float z, int shipId, int leg,
        out float destinationX, out float destinationZ)
    {
        int side = (shipId & 1) == 0 ? 1 : -1;
        int turn = (leg & 1) == 0 ? 1 : -1;
        switch (role)
        {
            case NavalRole.Patrol:
                destinationX = x + side * 1800f;
                destinationZ = z + turn * 2200f;
                break;
            case NavalRole.Screen:
                destinationX = x + side * 1200f;
                destinationZ = z + turn * 900f;
                break;
            case NavalRole.CoastalSupport:
                destinationX = x + side * 600f;
                destinationZ = z + turn * 500f;
                break;
            default:
                destinationX = x + side * 1000f;
                destinationZ = z;
                break;
        }
    }

    internal static bool CanRedirect(bool host, bool commanded, bool holding, bool inCombat,
        bool hasTask) => host && !commanded && !holding && !inCombat && hasTask;

    internal static bool WithinAssignment(float ax, float az, float bx, float bz)
    {
        float dx = ax - bx, dz = az - bz;
        return dx * dx + dz * dz <= AssignmentRadius * AssignmentRadius;
    }
}

internal static class ViewStateRules
{
    internal const float WaitingSeconds = 12f;
    internal const int LacksModuleQueries = 2;
    internal const float CommandResultSeconds = 6f;

    internal static TheaterViewState Decide(bool localEnabled, bool hasFaction, bool isServer, bool hasSnapshot, float ageSeconds,
        float secondsSinceFirstQuery, int unansweredQueries)
    {
        if (!localEnabled) return TheaterViewState.StaffOff;
        if (!hasFaction) return TheaterViewState.NoFaction;
        if (isServer) return TheaterViewState.Live;
        if (!hasSnapshot)
            return unansweredQueries >= LacksModuleQueries && secondsSinceFirstQuery >= WaitingSeconds
                ? TheaterViewState.HostLacksModule : TheaterViewState.WaitingForHost;
        return ageSeconds >= 0f && ageSeconds <= LivingWarRules.SnapshotFreshSeconds ? TheaterViewState.Live : TheaterViewState.Stale;
    }

    internal static bool CommandFresh(float nowUnscaled, float stampUnscaled)
    {
        float age = nowUnscaled - stampUnscaled;
        return age >= 0f && age <= CommandResultSeconds;
    }
}

internal static class SnapshotAge
{
    internal static float Host(float missionNow, float sensedAt)
    {
        if (!IsFinite(missionNow) || !IsFinite(sensedAt) || sensedAt < 0f) return -1f;
        return Math.Max(0f, missionNow - sensedAt);
    }

    internal static float Client(float sensedAgeAtSend, float unscaledNow, float receivedAt)
    {
        if (!IsFinite(sensedAgeAtSend) || !IsFinite(unscaledNow) || !IsFinite(receivedAt)) return -1f;
        return Math.Max(0f, sensedAgeAtSend) + Math.Max(0f, unscaledNow - receivedAt);
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}

internal sealed class FocusHistory
{
    internal const int Capacity = 4;
    internal const float LateWindowSeconds = 120f;

    private readonly int[] ids = new int[Capacity];
    private readonly float[] closedAt = new float[Capacity];
    private int count;
    private int live;

    internal void Observe(int liveOperationId, float now)
    {
        if (!float.IsFinite(now)) return;
        if (liveOperationId < 0) liveOperationId = 0;
        if (liveOperationId == live) return;
        if (live > 0) Close(live, now);
        live = liveOperationId;
    }

    internal bool Recent(int operationId, float now)
    {
        if (operationId <= 0 || !float.IsFinite(now)) return false;
        for (int i = 0; i < count; i++)
        {
            if (ids[i] != operationId) continue;
            float age = now - closedAt[i];
            return age >= 0f && age <= LateWindowSeconds;
        }
        return false;
    }

    private void Close(int operationId, float now)
    {
        if (count == Capacity)
        {
            Array.Copy(ids, 1, ids, 0, Capacity - 1);
            Array.Copy(closedAt, 1, closedAt, 0, Capacity - 1);
            count--;
        }
        ids[count] = operationId;
        closedAt[count] = now;
        count++;
    }
}

internal static class ForcesBuilder
{
    internal const int MaxMarks = 8;
    private const byte Unknown = 255;
    private const float MaxCoordinate = 1e6f, MaxDistance = 1e7f;

    internal static PhaseInput PhaseOf(in GroundOpReport r, bool haveReport) => new PhaseInput
    {
        HaveReport = haveReport, Steering = r.Steering, Groups = r.Groups, Rally = r.Rally, Line = r.Line, Assault = r.Assault,
        Contact = r.Contact, Withdraw = r.Withdraw, NearestToFixMeters = r.NearestToFixMeters,
    };

    internal static TheaterForcesView Of(in GroundOpReport r, GroundMark[] marks, int markCount)
    {
        var view = new TheaterForcesView
        {
            Groups = Count(r.Groups, 32), Vehicles = Count(r.Vehicles, 192), Formed = Count(r.Formed, 192),
            Rally = Count(r.Rally, 32), Line = Count(r.Line, 32), Assault = Count(r.Assault, 32), Contact = Count(r.Contact, 32), Withdraw = Count(r.Withdraw, 32),
            Moving = Count(r.Moving, 192), Steered = Count(r.Steered, 192), OnSlot = Count(r.OnSlot, 192), Stalled = Count(r.Stalled, 192),
            EtaSeconds = r.EtaSeconds < 0 ? (ushort)65535 : (ushort)Math.Min(3600, r.EtaSeconds),
            NearestToFixMeters = float.IsFinite(r.NearestToFixMeters) && r.NearestToFixMeters >= 0f ? Math.Min(MaxDistance, r.NearestToFixMeters) : -1f,
        };
        int count = marks == null ? 0 : Math.Min(Math.Min(markCount, marks.Length), MaxMarks * 2);
        var kept = new TheaterForceMark[Math.Clamp(count, 0, MaxMarks)];
        int n = 0;
        for (int i = 0; i < count && n < kept.Length; i++)
        {
            GroundMark m = marks[i];
            if (!(Math.Abs(m.X) <= MaxCoordinate) || !(Math.Abs(m.Z) <= MaxCoordinate)) continue;
            kept[n++] = new TheaterForceMark { X = m.X, Z = m.Z, Stage = (byte)Math.Min((int)m.Stage, 5), Alive = (byte)Math.Min((int)m.Alive, 6) };
        }
        view.Marks = n == kept.Length ? kept : Trim(kept, n);
        return view;
    }

    private static byte Count(int value, int max) => value < 0 ? Unknown : (byte)Math.Min(value, max);

    private static TheaterForceMark[] Trim(TheaterForceMark[] marks, int n)
    {
        var trimmed = new TheaterForceMark[n];
        Array.Copy(marks, trimmed, n);
        return trimmed;
    }
}
