using System;
using System.Collections.Generic;

namespace BoscaliSummer.Features.Wing.Domain.UnitControl;

internal enum LeaseResult : byte
{
    Granted = 0,
    DeniedAlreadyPossessed = 1,
    DeniedWrongFaction = 2,
    DeniedInvalid = 3,
}

internal readonly struct UnitControlLease
{
    public readonly uint UnitId;
    public readonly int PlayerId;
    public readonly string PlayerName;
    public readonly int FactionId;
    public readonly float GrantedAt;
    public readonly float LastInputAt;
    public readonly uint LastSeq;
    public readonly bool ExemptFromDeadman;

    public UnitControlLease(
        uint unitId,
        int playerId,
        string playerName,
        int factionId,
        float grantedAt,
        float lastInputAt,
        uint lastSeq,
        bool exemptFromDeadman)
    {
        UnitId = unitId;
        PlayerId = playerId;
        PlayerName = playerName ?? string.Empty;
        FactionId = factionId;
        GrantedAt = grantedAt;
        LastInputAt = lastInputAt;
        LastSeq = lastSeq;
        ExemptFromDeadman = exemptFromDeadman;
    }
}

/// <summary>
/// Server-authoritative multiplayer lease book enforcing:
/// 1) at most one possessor per unit,
/// 2) at most one active unit per player (possessing a new unit releases the old one),
/// 3) faction ownership verification,
/// 4) wrap-safe UDP sequence monotonicity, and
/// 5) deadman timeout expiration for stalled/disconnected remote clients.
/// </summary>
internal sealed class UnitControlLeaseBook
{
    public const float DefaultDeadmanTimeoutSeconds = 1.5f;

    private struct Entry
    {
        public uint UnitId;
        public int PlayerId;
        public string PlayerName;
        public int FactionId;
        public float GrantedAt;
        public float LastInputAt;
        public uint LastSeq;
        public bool HasAcceptedInput;
        public bool ExemptFromDeadman;

        public readonly UnitControlLease ToSnapshot() =>
            new UnitControlLease(UnitId, PlayerId, PlayerName, FactionId, GrantedAt, LastInputAt, LastSeq, ExemptFromDeadman);
    }

    private readonly Dictionary<uint, Entry> byUnit = new Dictionary<uint, Entry>(16);
    private readonly Dictionary<int, uint> byPlayer = new Dictionary<int, uint>(16);
    private readonly List<uint> scratchExpiredKeys = new List<uint>(8);

    public float DeadmanTimeoutSeconds { get; }
    public int Count => byUnit.Count;

    public UnitControlLeaseBook(float deadmanTimeoutSeconds = DefaultDeadmanTimeoutSeconds)
    {
        DeadmanTimeoutSeconds = MathF.Max(deadmanTimeoutSeconds, 0.2f);
    }

    public bool TryAcquire(
        uint unitId,
        int unitFactionId,
        int playerId,
        int playerFactionId,
        string playerName,
        float now,
        out uint releasedPreviousUnitId,
        out LeaseResult result,
        bool exemptFromDeadman = false)
    {
        releasedPreviousUnitId = 0u;
        if (unitId == 0u || playerId == 0)
        {
            result = LeaseResult.DeniedInvalid;
            return false;
        }

        if (unitFactionId != playerFactionId)
        {
            result = LeaseResult.DeniedWrongFaction;
            return false;
        }

        if (byUnit.TryGetValue(unitId, out Entry existingOnUnit))
        {
            if (existingOnUnit.PlayerId != playerId)
            {
                result = LeaseResult.DeniedAlreadyPossessed;
                return false;
            }

            // Refresh existing lease owned by the same player
            existingOnUnit.PlayerName = playerName ?? existingOnUnit.PlayerName;
            existingOnUnit.LastInputAt = now;
            existingOnUnit.ExemptFromDeadman = exemptFromDeadman;
            byUnit[unitId] = existingOnUnit;
            result = LeaseResult.Granted;
            return true;
        }

        // Enforce single active lease per player: release any previously possessed unit first
        if (byPlayer.TryGetValue(playerId, out uint prevUnitId) && prevUnitId != unitId)
        {
            releasedPreviousUnitId = prevUnitId;
            byUnit.Remove(prevUnitId);
            byPlayer.Remove(playerId);
        }

        var entry = new Entry
        {
            UnitId = unitId,
            PlayerId = playerId,
            PlayerName = playerName ?? string.Empty,
            FactionId = unitFactionId,
            GrantedAt = now,
            LastInputAt = now,
            LastSeq = 0u,
            HasAcceptedInput = false,
            ExemptFromDeadman = exemptFromDeadman,
        };

        byUnit[unitId] = entry;
        byPlayer[playerId] = unitId;
        result = LeaseResult.Granted;
        return true;
    }

    /// <summary>
    /// Validates lease ownership and monotonic sequence progression for an incoming client input packet.
    /// Drops stale, duplicate, or out-of-order UDP packets cleanly.
    /// </summary>
    public bool AcceptInput(uint unitId, int playerId, uint seq, float now)
    {
        if (!byUnit.TryGetValue(unitId, out Entry entry) || entry.PlayerId != playerId)
            return false;

        if (entry.HasAcceptedInput && !IsSequenceNewer(seq, entry.LastSeq))
            return false;

        entry.LastSeq = seq;
        entry.HasAcceptedInput = true;
        entry.LastInputAt = now;
        byUnit[unitId] = entry;
        return true;
    }

    /// <summary>Refreshes liveness without advancing sequence number (e.g., host keepalive).</summary>
    public bool Touch(uint unitId, int playerId, float now)
    {
        if (!byUnit.TryGetValue(unitId, out Entry entry) || entry.PlayerId != playerId)
            return false;

        entry.LastInputAt = now;
        byUnit[unitId] = entry;
        return true;
    }

    public bool ReleaseByUnit(uint unitId, out int previousPlayerId)
    {
        previousPlayerId = 0;
        if (!byUnit.TryGetValue(unitId, out Entry entry))
            return false;

        previousPlayerId = entry.PlayerId;
        byUnit.Remove(unitId);
        if (byPlayer.TryGetValue(entry.PlayerId, out uint mappedUnit) && mappedUnit == unitId)
            byPlayer.Remove(entry.PlayerId);
        return true;
    }

    public bool ReleaseByPlayer(int playerId, out uint releasedUnitId)
    {
        releasedUnitId = 0u;
        if (!byPlayer.TryGetValue(playerId, out uint unitId))
            return false;

        releasedUnitId = unitId;
        byPlayer.Remove(playerId);
        if (byUnit.TryGetValue(unitId, out Entry entry) && entry.PlayerId == playerId)
            byUnit.Remove(unitId);
        return true;
    }

    /// <summary>
    /// Expires any non-exempt lease whose last input is older than <see cref="DeadmanTimeoutSeconds"/>.
    /// </summary>
    public int PruneExpired(float now, List<UnitControlLease> expiredOut)
    {
        expiredOut?.Clear();
        if (byUnit.Count == 0) return 0;

        scratchExpiredKeys.Clear();
        foreach (KeyValuePair<uint, Entry> kv in byUnit)
        {
            Entry entry = kv.Value;
            if (!entry.ExemptFromDeadman && now - entry.LastInputAt > DeadmanTimeoutSeconds)
            {
                scratchExpiredKeys.Add(kv.Key);
                expiredOut?.Add(entry.ToSnapshot());
            }
        }

        for (int i = 0; i < scratchExpiredKeys.Count; i++)
        {
            uint unitId = scratchExpiredKeys[i];
            if (byUnit.TryGetValue(unitId, out Entry entry))
            {
                byUnit.Remove(unitId);
                if (byPlayer.TryGetValue(entry.PlayerId, out uint mapped) && mapped == unitId)
                    byPlayer.Remove(entry.PlayerId);
            }
        }

        return scratchExpiredKeys.Count;
    }

    public bool IsUnitPossessed(uint unitId) => unitId != 0u && byUnit.ContainsKey(unitId);

    public bool TryGetLeaseByUnit(uint unitId, out UnitControlLease lease)
    {
        if (byUnit.TryGetValue(unitId, out Entry entry))
        {
            lease = entry.ToSnapshot();
            return true;
        }
        lease = default;
        return false;
    }

    public bool TryGetLeaseByPlayer(int playerId, out UnitControlLease lease)
    {
        if (byPlayer.TryGetValue(playerId, out uint unitId) && byUnit.TryGetValue(unitId, out Entry entry))
        {
            lease = entry.ToSnapshot();
            return true;
        }
        lease = default;
        return false;
    }

    public string GetPossessorName(uint unitId) =>
        byUnit.TryGetValue(unitId, out Entry entry) ? entry.PlayerName : null;

    public void Clear()
    {
        byUnit.Clear();
        byPlayer.Clear();
        scratchExpiredKeys.Clear();
    }

    /// <summary>Wrap-safe RFC 1982 serial comparison for 32-bit unsigned packet sequences.</summary>
    public static bool IsSequenceNewer(uint incoming, uint last) =>
        incoming != last && unchecked((int)(incoming - last)) > 0;
}

internal readonly struct KillCreditEntry
{
    public readonly uint UnitId;
    public readonly int PlayerId;
    public readonly string PlayerName;
    public readonly bool IsActivePossession;
    public readonly float ExpiresAt;

    public KillCreditEntry(uint unitId, int playerId, string playerName, bool isActivePossession, float expiresAt)
    {
        UnitId = unitId;
        PlayerId = playerId;
        PlayerName = playerName ?? string.Empty;
        IsActivePossession = isActivePossession;
        ExpiresAt = expiresAt;
    }
}

/// <summary>
/// Tracks unit-to-player kill attribution (<c>PersistentUnit.player</c>) with a 15-second post-exit grace tail
/// so shells and missiles already in flight when the player exits still credit the player.
/// </summary>
internal sealed class KillCreditLedger
{
    public const float DefaultGraceTailSeconds = 15f;

    private readonly Dictionary<uint, KillCreditEntry> entries = new Dictionary<uint, KillCreditEntry>(16);
    private readonly List<uint> scratchExpired = new List<uint>(8);

    public int Count => entries.Count;

    public void BeginPossession(uint unitId, int playerId, string playerName)
    {
        if (unitId == 0u || playerId == 0) return;
        entries[unitId] = new KillCreditEntry(unitId, playerId, playerName ?? string.Empty, true, float.PositiveInfinity);
    }

    public void EndPossession(uint unitId, int playerId, float now, float graceTailSeconds = DefaultGraceTailSeconds)
    {
        if (unitId == 0u) return;
        if (!entries.TryGetValue(unitId, out KillCreditEntry current))
            return;

        // Do not overwrite if a different player has already taken over this unit
        if (playerId != 0 && current.PlayerId != playerId)
            return;

        float tail = MathF.Max(graceTailSeconds, 0f);
        if (tail <= 0f)
        {
            entries.Remove(unitId);
            return;
        }

        entries[unitId] = new KillCreditEntry(unitId, current.PlayerId, current.PlayerName, false, now + tail);
    }

    public bool TryGetCreditedPlayer(uint unitId, float now, out int playerId, out string playerName)
    {
        if (entries.TryGetValue(unitId, out KillCreditEntry entry) &&
            (entry.IsActivePossession || now <= entry.ExpiresAt))
        {
            playerId = entry.PlayerId;
            playerName = entry.PlayerName;
            return true;
        }

        playerId = 0;
        playerName = null;
        return false;
    }

    /// <summary>
    /// Removes expired grace-tail entries and outputs their unit IDs so server runtime can restore
    /// <c>PersistentUnit.player</c> back to its original value.
    /// </summary>
    public int PruneExpired(float now, List<uint> expiredUnitIdsOut)
    {
        expiredUnitIdsOut?.Clear();
        if (entries.Count == 0) return 0;

        scratchExpired.Clear();
        foreach (KeyValuePair<uint, KillCreditEntry> kv in entries)
        {
            KillCreditEntry entry = kv.Value;
            if (!entry.IsActivePossession && now > entry.ExpiresAt)
            {
                scratchExpired.Add(kv.Key);
                expiredUnitIdsOut?.Add(kv.Key);
            }
        }

        for (int i = 0; i < scratchExpired.Count; i++)
            entries.Remove(scratchExpired[i]);

        return scratchExpired.Count;
    }

    public bool Remove(uint unitId) => entries.Remove(unitId);

    public void Clear()
    {
        entries.Clear();
        scratchExpired.Clear();
    }
}
