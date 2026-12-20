using System;
using System.Collections.Generic;
using NuclearOption.Networking;
using BoscaliSummer.Features.Wing.Domain.UnitControl;

namespace BoscaliSummer.Features.Wing.Runtime.UnitControl;

/// <summary>
/// Server-side kill attribution bridge backed by <see cref="KillCreditLedger"/>.
/// Assigns <c>PersistentUnit.player</c> while a player possesses a ground vehicle, ship, or emplacement
/// and preserves credit for a 15-second grace tail after exit so shells/missiles in flight still score.
/// </summary>
internal sealed class KillCreditTracker
{
    private struct Snapshot
    {
        public Player OriginalPlayer;
        public string OriginalName;
    }

    private readonly KillCreditLedger ledger = new KillCreditLedger();
    private readonly Dictionary<uint, Snapshot> originals = new Dictionary<uint, Snapshot>(16);
    private readonly List<uint> scratchExpired = new List<uint>(8);

    public void Begin(Unit unit, Player player, int playerId)
    {
        if (!GameAccess.IsServer() || unit == null || player == null || !unit.persistentID.IsValid)
            return;

        uint unitId = unit.persistentID.Id;
        string playerName = player.GetDisplayName(PlayerNameContext.Other) ?? string.Empty;

        if (UnitRegistry.TryGetPersistentUnit(unit.persistentID, out PersistentUnit pu) && pu != null)
        {
            if (!originals.ContainsKey(unitId))
            {
                originals[unitId] = new Snapshot
                {
                    OriginalPlayer = pu.player,
                    OriginalName = pu.unitName ?? unit.unitName ?? string.Empty,
                };
            }

            pu.player = player;
            string code = unit.definition != null && !string.IsNullOrEmpty(unit.definition.code)
                ? unit.definition.code
                : (unit.definition != null ? unit.definition.unitName : unit.unitName);
            if (!string.IsNullOrEmpty(playerName) && !string.IsNullOrEmpty(code))
                pu.unitName = playerName + " [" + code + "]";
        }

        ledger.BeginPossession(unitId, playerId, playerName);
    }

    public void End(PersistentID unitId, int playerId, float now)
    {
        if (!GameAccess.IsServer() || !unitId.IsValid)
            return;

        ledger.EndPossession(unitId.Id, playerId, now, KillCreditLedger.DefaultGraceTailSeconds);
    }

    public void OnUnitDestroyed(PersistentID unitId)
    {
        if (!unitId.IsValid) return;
        uint raw = unitId.Id;
        ledger.Remove(raw);
        originals.Remove(raw);
    }

    public void Tick(float now)
    {
        if (!GameAccess.IsServer() || ledger.Count == 0)
            return;

        int expiredCount = ledger.PruneExpired(now, scratchExpired);
        for (int i = 0; i < expiredCount; i++)
            RestoreUnit(scratchExpired[i]);
    }

    public bool TryGetCreditedPlayer(PersistentID unitId, float now, out int playerId, out string playerName)
    {
        if (!unitId.IsValid)
        {
            playerId = 0;
            playerName = null;
            return false;
        }
        return ledger.TryGetCreditedPlayer(unitId.Id, now, out playerId, out playerName);
    }

    public void Reset()
    {
        if (GameAccess.IsServer() && originals.Count > 0)
        {
            scratchExpired.Clear();
            foreach (uint unitId in originals.Keys)
                scratchExpired.Add(unitId);

            for (int i = 0; i < scratchExpired.Count; i++)
                RestoreUnit(scratchExpired[i]);
        }

        originals.Clear();
        ledger.Clear();
        scratchExpired.Clear();
    }

    private void RestoreUnit(uint rawId)
    {
        if (!originals.TryGetValue(rawId, out Snapshot snap))
            return;

        originals.Remove(rawId);
        try
        {
            if (UnitRegistry.TryGetPersistentUnit(new PersistentID { Id = rawId }, out PersistentUnit pu) && pu != null)
            {
                pu.player = snap.OriginalPlayer != null ? snap.OriginalPlayer : null;
                if (!string.IsNullOrEmpty(snap.OriginalName))
                    pu.unitName = snap.OriginalName;
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("UnitControl.KillCreditRestore", ex);
        }
    }
}
