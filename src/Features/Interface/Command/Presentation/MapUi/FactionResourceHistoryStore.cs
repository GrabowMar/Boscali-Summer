using System.Collections.Generic;
using UnityEngine;
using BoscaliSummer.Core.Contracts;
using BoscaliSummer.Core.Contracts.Scope;
using BoscaliSummer.Core.Game;
using BoscaliSummer.Core.Services;

namespace BoscaliSummer.Features.Command.Presentation.MapUi
{
    internal static class FactionResourceHistoryStore
    {
        private const int MaximumFactions = 8;
        private static readonly Dictionary<int, MfdResourceHistory> histories =
            new Dictionary<int, MfdResourceHistory>();

        internal static MfdResourceHistory For(FactionHQ hq)
        {
            if (hq == null) return null;
            int id = hq.GetInstanceID();
            if (histories.TryGetValue(id, out MfdResourceHistory history)) return history;
            if (histories.Count >= MaximumFactions) return null;
            history = new MfdResourceHistory();
            histories.Add(id, history);
            return history;
        }

        internal static void Sample()
        {
            Dictionary<Faction, FactionHQ>.ValueCollection hqs = FactionRegistry.GetAllHQs();
            if (hqs == null) return;
            float now = Time.time;
            foreach (FactionHQ hq in hqs)
            {
                if (hq == null) continue;
                MfdResourceHistory history = For(hq);
                if (history == null || !history.Due(now)) continue;
                history.Sample(now, hq.factionFunds, hq.GetWarheadStockpile(),
                    Manpower(hq), Morale(hq));
            }
        }

        internal static float Manpower(FactionHQ hq)
        {
            if (hq == null || hq.missionStatsTracker == null) return float.NaN;
            MissionStatsTracker.TypeStat stats = hq.missionStatsTracker.manpower;
            return stats.buildings.current + stats.vehicles.current +
                   stats.ships.current + stats.aircraft.current;
        }

        internal static float Morale(FactionHQ hq)
        {
            return hq != null && ModuleServices.TryGet(out IFactionMoraleView view) &&
                view.TryGetShownMorale(hq.GetInstanceID(), out float morale, out _) ? morale : float.NaN;
        }

        internal static void Clear() => histories.Clear();
    }
}
