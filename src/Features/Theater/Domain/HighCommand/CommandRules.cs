using System.Collections.Generic;
using System;
using BoscaliSummer.Core.Math;
using System.Globalization;

namespace BoscaliSummer.Features.Theater.Domain.HighCommand;

internal static class CommandTier
{
    public const int Theater = 0;
    public const int Component = 1;
    public const int Base = 2;

    public const int SlotCount = 6;

    public const int MaximumSlots = 8;

    public static int Weight(int tier) => tier == Theater ? 3 : tier == Component ? 2 : 1;

    public static string Rank(int tier) =>
        tier == Theater ? "GEN" : tier == Component ? "MAJ GEN" : "COL";
}

internal sealed class BountyLedger
{
    public const int MaxClaims = 512;
    private const int Offices = 64;

    private readonly HashSet<long> claims = new HashSet<long>();

    private static long Key(int killer, int office) => ((long)killer << 8) | (long)(office & 0xFF);

    public bool TryClaim(int killer, int office) =>
        office >= 0 && office < Offices && claims.Count < MaxClaims && claims.Add(Key(killer, office));

    public bool Claimed(int killer, int office) =>
        office >= 0 && office < Offices && claims.Contains(Key(killer, office));

    public void Clear() => claims.Clear();
}

internal sealed class SeedStream
{
    private uint state;

    public SeedStream(uint seed) => state = seed == 0u ? 0x9E3779B9u : seed;

    public uint Next()
    {
        unchecked
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }
    }

    public int Range(int count) => count <= 1 ? 0 : (int)(Next() % (uint)count);

    public T Pick<T>(T[] items) => items[Range(items.Length)];

    public bool Chance(int percent) => Range(100) < percent;
}

internal static class CommandEconomy
{
    public static int BountyFunds(int tier, int baseFunds, int componentFunds, int theaterFunds,
        float traitMultiplier)
    {
        int funds = tier == CommandTier.Theater ? theaterFunds
                  : tier == CommandTier.Component ? componentFunds
                  : baseFunds;
        float value = funds * Math.Max(0.1f, traitMultiplier);
        if (value <= 0f || float.IsNaN(value) || float.IsInfinity(value)) return 0;
        return (int)Math.Round(value);
    }

    public static int Stipend(int baseAmount, float liveWeight, float cohesion)
    {
        if (baseAmount <= 0 || liveWeight <= 0f) return 0;
        float scale = 0.6f + 0.4f * Scalar.Clamp01(cohesion);
        float value = baseAmount * liveWeight * scale;
        if (float.IsNaN(value) || float.IsInfinity(value)) return 0;
        return (int)Math.Round(value);
    }
}

internal enum CommanderStatus : byte
{
    Active = 0,
    InTransit = 1,
    Disrupted = 2,
}

internal sealed class CommandSlot
{
    public int Id;
    public int ParentId;
    public int Tier;
    public string Role;
    public string SiteName;
    public CommandPerson Person;
    public CommanderStatus Status;
    public float StatusUntil;

    public float AlertUntil = 0f;

    public CommandSlot(int id, int parentId, int tier, string role, string siteName)
    {
        Id = id; ParentId = parentId; Tier = tier; Role = role;
        SiteName = siteName ?? "FIELD HQ";
        StatusUntil = 0f;
    }
}

internal static class StaffWords
{
    public const float PostSightMetres = 2600f;

    public const string ModuleOff = "Chain of command is off on this host: set HighCommand.Enabled in its config.";
    public const string WaitingMission = "Waiting for a running mission.";
    public const string NoFaction = "Join a faction to see its chain of command.";
    public const string NoStaff = "No command staff formed for your faction: it needs a land airbase, not a carrier.";

    public const string NoEnemyPost = "No enemy command post confirmed: fly within 2.6 km of an enemy airbase to find one.";
    public const string WaitingBoard = "Waiting for the staff board.";
    public const string NoAnswer = "No answer from the host: it may run another build or have HighCommand turned off.";

    private const int MaximumRank = 8, MaximumName = 24, MaximumCause = 43;
    private const int MaximumFunds = 100000;

    public static string Stale(float seconds) =>
        !float.IsFinite(seconds) ? "Staff board is out of date: waiting for the host." :
        "Staff board is " + ((int)Math.Clamp(seconds, 0f, 99999f)).ToString(CultureInfo.InvariantCulture) + " s old: waiting for the host.";

    public static string KillLine(int funds, string rank, string name, string cause) =>
        ("BOUNTY +" + Math.Clamp(funds, 0, MaximumFunds).ToString(CultureInfo.InvariantCulture) + " · " + Who(rank, name) + " " + Clip(cause, MaximumCause)).TrimEnd();

    public static string ClaimedLine(string rank, string name) => ("NO BOUNTY, OFFICE ALREADY CLAIMED · " + Who(rank, name)).TrimEnd();

    public static string AfieldLine(string rank, string name) => (Who(rank, name) + " WAS AFIELD · POST DESTROYED, NO BOUNTY").TrimStart();

    private static string Who(string rank, string name) => (Clip(rank, MaximumRank) + " " + Clip(name, MaximumName)).Trim();

    private static string Clip(string text, int maximum) =>
        string.IsNullOrEmpty(text) ? "" : text.Length <= maximum ? text : text.Substring(0, maximum).TrimEnd();
}

internal static class CommandSnapshotRules
{
    public const int MaximumNodes = 32;
    public const int MaximumIdentifier = 64;
    public const int MaximumTier = 2;
    public const int MaximumLogRows = 6;
    public const int MaximumLogText = 96;
    public const int MaximumBounty = 100000;
    public const byte FlagsMask = 0x7F;
    public const float MaximumIntelAge = 600f;
    public const float MaximumLogAge = 900f;
    public const float MaximumCoordinate = 2000000f;

    public static bool ValidHeader(float cohesion, int active, int kia) =>
        float.IsFinite(cohesion) && cohesion >= 0f && cohesion <= 1f &&
        active >= 0 && active <= CommandTier.MaximumSlots * 8 &&
        kia >= 0 && kia <= CommandTier.MaximumSlots * 8;

    public static bool ValidNode(int id, int parentId, byte tier, byte flags,
        float intelAge, float weight, float x, float z, int bounty) =>
        id >= 0 && id < MaximumIdentifier &&
        parentId >= -1 && parentId < MaximumIdentifier &&
        tier <= MaximumTier &&
        (flags & ~FlagsMask) == 0 &&
        float.IsFinite(intelAge) && intelAge >= -1f && intelAge <= MaximumIntelAge &&
        float.IsFinite(weight) && weight >= 0f && weight <= 1f &&
        float.IsFinite(x) && float.IsFinite(z) &&
        x >= -MaximumCoordinate && x <= MaximumCoordinate &&
        z >= -MaximumCoordinate && z <= MaximumCoordinate &&
        bounty >= 0 && bounty <= MaximumBounty;

    public static bool ValidLogRow(int targetId, byte tone, string text, float age) =>
        targetId >= -1 && targetId < MaximumIdentifier &&
        tone <= (byte)CommanderLogTone.Alert &&
        text != null && text.Length <= MaximumLogText &&
        float.IsFinite(age) && age >= 0f && age <= MaximumLogAge;
}

internal struct PostCandidate
{
    public int Id, Tier;

    public float Distance;

    public bool Claimed;
}

internal static class StrikePostRules
{
    public static int Pick(PostCandidate[] candidates, int count, float maxMetres, Predicate<int> skip)
    {
        if (candidates == null) return -1;
        if (count > candidates.Length) count = candidates.Length;
        bool limited = maxMetres > 0f;
        int best = -1;
        float bestDistance = 0f;
        for (int i = 0; i < count; i++)
        {
            PostCandidate c = candidates[i];
            if (c.Claimed || (skip != null && skip(c.Id))) continue;
            float distance = float.IsNaN(c.Distance) ? float.PositiveInfinity : c.Distance;
            if (limited && distance > maxMetres) continue;
            if (best >= 0)
            {
                PostCandidate b = candidates[best];
                bool better = distance < bestDistance ||
                    distance == bestDistance && (c.Tier < b.Tier || c.Tier == b.Tier && c.Id < b.Id);
                if (!better) continue;
            }
            best = i;
            bestDistance = distance;
        }
        return best;
    }
}

internal sealed class CommandLog
{
    public const int Capacity = 6;
    public const int MaximumText = 96;

    private readonly CommandLogEntry[] entries = new CommandLogEntry[Capacity];
    private int head;
    private int count;

    public int Count => count < Capacity ? count : Capacity;

    public void Append(int targetId, CommanderLogTone tone, string text, float time)
    {
        entries[head] = new CommandLogEntry
        {
            TargetId = targetId,
            Tone = tone,
            Text = Bounded(text),
            Time = time,
        };
        head = (head + 1) % Capacity;
        if (count < Capacity) count++;
    }

    public CommandLogEntry this[int index]
    {
        get
        {
            if (index < 0 || index >= Count) return default;
            int at = (head - 1 - index) % Capacity;
            return entries[at < 0 ? at + Capacity : at];
        }
    }

    public static string Bounded(string text) =>
        string.IsNullOrEmpty(text) ? ""
        : text.Length > MaximumText ? text.Substring(0, MaximumText)
        : text;
}

internal struct CommandLogEntry
{
    public int TargetId;
    public CommanderLogTone Tone;
    public string Text;
    public float Time;
}
